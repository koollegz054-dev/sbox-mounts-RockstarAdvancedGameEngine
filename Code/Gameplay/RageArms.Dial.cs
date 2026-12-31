using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Weapons;

namespace RageMounts.Gameplay;

/// <summary>
/// Which weapon they have and how much there is for it, as each game shows that: GTA IV with a picture in the upper right
/// corner, and Red Dead with a number over its map. All but GTA IV have a wheel to pick from while a key is held.
/// </summary>
internal sealed partial class RageArms
{
	/// <summary>The key s&amp;box shows who's playing with, which is the one both games have their wheel on.</summary>
	const string DialKey = "Score";
	/// <summary>How far the mouse can go from the middle, in degrees it would turn them, and how far it has to for it to mean something.</summary>
	const float Farthest = 6, Nearest = 2.5f;

	bool dialing;
	int slot;
	Vector2 pointer;
	/// <summary>When it was opened, in seconds as they really go by.</summary>
	float opened;
	/// <summary>What they last had from each of its places.</summary>
	readonly Arm[] picked = new Arm[WeaponDial.Slots];

	/// <summary>Each game's wheel has other places, and not for the same things.</summary>
	bool Five => body.Game == RageGame.GtaV;
	bool Second => body.Game == RageGame.Rdr2;
	int PlaceOf( WeaponSpec spec ) => Five ? FiveDial.Of( spec ) : Second ? RedDial.Of( spec ) : (int)WeaponDial.Of( spec );
	(float X, float Y) WayTo( int place ) => Five ? FiveDial.Place( place ) : Second ? RedDial.Place( place ) : WeaponDial.Place( (DialSlot)place );
	int Towards( Vector2 way ) => Five ? FiveDial.Towards( way.x, way.y ) : Second ? RedDial.Towards( way.x, way.y ) : (int)WeaponDial.Towards( way.x, way.y );
	/// <summary>What they have for one of its places. Bare hands are in one of them, and nothing is what stands for those.</summary>
	Arm[] In( int place )
	{
		if ( Second && (place is RedDial.OffHand or RedDial.Pair) )
		{
			var main = Shown( RedDial.Hip );
			var extras = owned.Where( x => x != main && x.Spec is { Game: RageGame.Rdr2, Kind: WeaponKind.Pistol, Gun: true } ).ToArray();
			if ( place == RedDial.OffHand ) return extras;
			return main?.Spec is { Game: RageGame.Rdr2, Kind: WeaponKind.Pistol, Gun: true } && extras.Length > 0 ? [main] : [];
		}
		return [.. owned.Where( x => x.Spec is { } spec && PlaceOf( spec ) == place ), .. PlaceOf( null ) == place ? new Arm[] { null } : []];
	}
	/// <summary>Which of the weapons in one of its places shows there.</summary>
	Arm Shown( int place ) => In( place ) is { Length: > 0 } here ? here.Contains( picked[place] ) ? picked[place] : here[0] : null;
	/// <summary>What's in their hands, or will be in a moment.</summary>
	Arm Now => swapping ? wanted : held;

	/// <summary>
	/// Looks after the wheel. This has to be before anything else that frame, as turning the mouse picks a weapon then and
	/// doesn't turn them, and the key would bring up s&amp;box's list of players.
	/// </summary>
	/// <param name="control">Whether the keys are theirs.</param>
	public void Dial( bool control )
	{
		if ( body.Game == RageGame.GtaIv ) return;
		var may = control && !eye.Firing && !stowed;
		var down = may && Input.Down( DialKey );
		if ( down ) Input.Clear( DialKey );
		if ( down && !dialing )
		{
			(dialing, slot, pointer, opened) = (true, partner is not null ? RedDial.Pair : offOnly ? RedDial.OffHand : PlaceOf( Now?.Spec ), 0, RealTime.Now);
			picked[slot] = Now;
			if ( partner is not null ) (picked[RedDial.Hip], picked[RedDial.OffHand]) = (Now, partner);
			var (x, y) = WayTo( slot );
			pointer = new Vector2( x, y ).Normal * (Nearest + 1);
			Skin?.Opened();
			if ( Five || Second ) Pace.Ask( pawn.Scene, "wheel", Five ? FiveDial.Slowness : RedDial.Slowness );
		}
		if ( !dialing ) return;
		if ( !down )
		{
			Shut();
			// Pointing at nothing changes nothing
			if ( may && In( slot ).Length > 0 )
			{
				var chosen = Shown( slot );
				if ( Second && slot == RedDial.Pair ) Choose( chosen, Shown( RedDial.OffHand ) );
				else if ( chosen != Now || partner is not null || offOnly ) Choose( chosen, left: Second && slot == RedDial.OffHand );
			}
			return;
		}
		var look = Input.AnalogLook;
		Input.AnalogLook = default;
		pointer += new Vector2( -look.yaw, look.pitch );
		if ( pointer.Length > Farthest ) pointer = pointer.Normal * Farthest;
		if ( pointer.Length > Nearest && Towards( pointer ) is var there && there != slot ) { slot = there; Skin?.Click( moved: true ); }
		var turn = Input.MouseWheel.y + (Input.Pressed( "SlotPrev" ) ? 1 : 0) - (Input.Pressed( "SlotNext" ) ? 1 : 0);
		if ( turn == 0 || In( slot ) is not { Length: > 1 } here ) return;
		var next = Array.IndexOf( here, Shown( slot ) ) + (turn > 0 ? -1 : 1);
		picked[slot] = here[(next + here.Length) % here.Length];
		Skin?.Click( moved: false );
	}

	/// <summary>Closes the wheel, whatever it was on.</summary>
	void Shut()
	{
		if ( !dialing ) return;
		dialing = false;
		Pace.Ask( pawn.Scene, "wheel", 1 );
	}

	HudSkin Skin => HudSkin.Of( body );

	/// <summary>How much there is for a weapon, as they'd find it when they take it out.</summary>
	(int Loaded, int Spare) Left( Arm arm ) => arm == held ? (play.Loaded, play.Spare) : (arm.Loaded, arm.Spare);

	// ---- GTA IV

	/// <summary>How far down what's in the corner reaches, on a screen that's 1080 high, for whatever else goes there.</summary>
	internal static float CornerEnds => RealTime.Now - cornerShown < 0.25f ? cornerEnds : 0;
	static float cornerEnds, cornerShown = -10;

	/// <summary>What's in their hands, in the upper right corner, with how much there is for it underneath. That's all as its hud.dat has it.</summary>
	void Corner( Painter painter, Vector2 size, float scale )
	{
		var arm = Now;
		if ( arm is null && named <= 0 ) return;
		var (skin, spec) = (Skin, arm?.Spec);
		// Whatever comes from the other game has a picture there
		var shelf = arm?.Source is { } source ? HudSkin.Of( source ) : skin;
		var icon = shelf?.Of( spec?.Model );
		var tint = Color.White.WithAlpha( arm is null ? Math.Clamp( named * 2, 0, 1 ) : 1 );
		var (right, top) = (size.x - 123 * scale, 27 * scale);
		var bottom = top;
		if ( icon is not null )
		{
			var (wide, high) = (HudSkin.IconWidth * scale, HudSkin.IconHeight * scale);
			// GTA V's are cut to what's drawn, so they fit in there somehow
			if ( icon.Wide > 0 && Math.Min( wide / icon.Picture.Width, high / icon.Picture.Height ) is var fits ) (wide, high) = (icon.Picture.Width * fits, icon.Picture.Height * fits);
			else if ( icon.Picture.Width > icon.Picture.Height * 3 ) high = wide * icon.Picture.Height / icon.Picture.Width;
			painter.Texture( icon.Picture, new Rect( right - wide, top, wide, high ), tint );
			bottom = top + high * icon.Bottom;
		}
		// Some have none, such as what was only ever meant for a mission
		else if ( arm is not null && shelf?.Lacks( spec?.Model ) != false ) { Say( painter, spec?.Title ?? arm.Name, 24 * scale, new Vector2( right, top + 30 * scale ), Color.White ); bottom = top + 44 * scale; }
		if ( spec is { Melee: false } && arm is not null ) bottom = Count( painter, skin, spec, Left( arm ), new Vector2( size.x - 136 * scale, bottom + 4 * scale ), scale );
		(cornerEnds, cornerShown) = (bottom / scale, RealTime.Now);
	}

	/// <summary>What's left altogether in white, and what's loaded in grey after it.</summary>
	/// <param name="at">Its upper right corner.</param>
	/// <returns>How far down it goes.</returns>
	static float Count( Painter painter, HudSkin skin, WeaponSpec spec, (int Loaded, int Spare) left, Vector2 at, float scale )
	{
		// The place of a figure on its sheet has some room over it and under it
		var tall = 41 * scale;
		var both = spec.Gun && spec.Clip > 1;
		var (rest, loaded) = (both ? $"{left.Spare}" : $"{left.Loaded + left.Spare}", both ? $"{left.Loaded}" : "");
		if ( skin?.Writes != true )
		{
			Say( painter, both ? $"{rest}  {loaded}" : rest, 28 * scale, new Vector2( at.x, at.y + 24 * scale ), Color.White );
			return at.y + 40 * scale;
		}
		var (white, grey) = (new Color( 225 / 255f, 225 / 255f, 225 / 255f ), new Color( 100 / 255f, 100 / 255f, 100 / 255f ));
		var line = at.y + tall;
		var x = at.x - skin.Measure( loaded, tall );
		skin.Write( painter, loaded, new Vector2( x, line ), tall, Ink.White, grey );
		if ( both ) x -= 9 * scale;
		skin.Write( painter, rest, new Vector2( x - skin.Measure( rest, tall ), line ), tall, Ink.White, white );
		return line;
	}

	// ---- Red Dead

	/// <summary>How much is loaded and how much more there is, over the map, and what they've just taken out.</summary>
	void Counter( Painter painter, Vector2 size, float scale )
	{
		var arm = swapping ? wanted : held;
		var skin = Skin;
		var at = new Vector2( RageMinimap.Side * scale, size.y - (RageMinimap.Top + 16) * scale );
		if ( arm?.Spec is { Melee: false } spec )
		{
			var (loaded, spare) = Left( arm );
			var text = spec.Gun ? $"{loaded}/{spare}" : $"{loaded + spare}";
			if ( skin?.Writes == true ) skin.Write( painter, text, at, 34 * scale, Ink.Black, Color.White );
			else SayLeft( painter, text, 32 * scale, at );
			at.y -= 50 * scale;
		}
		if ( named <= 0 && !swapping || dialing ) return;
		var name = arm is null ? "Unarmed" : arm.Spec?.Title ?? arm.Name;
		var tint = Color.White.WithAlpha( swapping ? 1 : Math.Clamp( named * 2, 0, 1 ) );
		if ( skin?.Writes == true && Plain( skin, ref name ) ) skin.Write( painter, name, at, 24 * scale, Ink.White, tint );
		else SayLeft( painter, name, 22 * scale, at );
	}

	/// <summary>Takes out of a name what the game has no letters for.</summary>
	static bool Plain( HudSkin skin, ref string name )
	{
		name = new string( name.Where( skin.Has ).ToArray() ).Trim();
		return name.Length > 0;
	}

	static void SayLeft( Painter painter, string text, float size, Vector2 at )
	{
		var style = TextStyle.Default.WithSize( size ).WithBold().WithAlignment( TextFlag.LeftBottom );
		var box = new Rect( at.x, at.y - size * 1.5f, 800, size * 1.6f );
		painter.TextStyle = style.WithColor( Color.Black.WithAlpha( 0.7f ) );
		painter.Text( text, new Rect( box.Left + size * 0.07f, box.Top + size * 0.07f, box.Width, box.Height ) );
		painter.TextStyle = style.WithColor( Color.White );
		painter.Text( text, box );
	}

	/// <summary>The wheel, with what they've got in its eight places.</summary>
	void Wheel( Painter painter, Vector2 size )
	{
		if ( Skin is not { } skin ) return;
		// Its screen is 720 high
		var scale = size.y / 720;
		var middle = new Vector2( size.x / 2, size.y / 2 - WeaponDial.Up * scale );
		var pale = new Color( 0.88f, 0.88f, 0.88f );
		if ( skin.Part( WeaponDial.Ring ) is { } ring ) painter.Texture( ring, Around( middle, WeaponDial.Across * scale, WeaponDial.Across * scale ), Color.White );
		else { painter.Stroke = Stroke.None; painter.Fill = Color.Black.WithAlpha( 0.7f ); painter.Ring( middle, 174 * scale, 176 * scale ); }
		if ( skin.Part( WeaponDial.Arc ) is { } arc )
		{
			var to = pointer.Length > 0.1f ? pointer : new Vector2( 0, -1 );
			using var _ = painter.Scope();
			painter.Translate( middle );
			painter.Rotate( MathF.Atan2( to.x, -to.y ) * 180 / MathF.PI );
			var part = WeaponDial.ArcSize * scale;
			painter.Texture( arc, new Rect( -WeaponDial.ArcX * part, -WeaponDial.ArcY * part, 1280 * part, 480 * part ), Color.White.WithAlpha( 0.75f ) );
		}
		for ( var i = 0; i < WeaponDial.Slots; i++ )
		{
			var (place, on) = ((DialSlot)i, i == slot);
			var (x, y) = WeaponDial.Place( place );
			var at = middle + new Vector2( x, y ) * scale;
			if ( skin.Part( WeaponDial.Back ) is { } back ) painter.Texture( back, Around( at, WeaponDial.Backing * scale, WeaponDial.Backing * scale ), pale.WithAlpha( on ? 0.5f : 0.2f ) );
			else Dot( painter, at, WeaponDial.Backing / 2 * scale, pale.WithAlpha( on ? 0.4f : 0.15f ) );
			var arm = Shown( i );
			if ( arm is null && place != DialSlot.Fists )
			{
				if ( skin.Part( WeaponDial.Crosses[i % WeaponDial.Crosses.Length] ) is { } cross ) painter.Texture( cross, Around( at, 52 * scale, 52 * scale ), new Color( 0.55f, 0.55f, 0.55f, on ? 0.9f : 0.6f ) );
				continue;
			}
			var spec = arm?.Spec;
			var part = WeaponDial.Size( place, on ) * scale;
			// All of them, so the next one there doesn't have to be waited for
			foreach ( var other in In( i ) ) if ( other is not null ) _ = HudSkin.Of( other.Source )?.Of( other.Name );
			var shelf = arm is null ? skin : HudSkin.Of( arm.Source );
			if ( shelf?.Of( arm?.Name ) is { } icon )
			{
				// GTA IV's are half as wide for how tall they are
				var high = Math.Min( WeaponDial.PictureHeight * (arm?.Source.Game == RageGame.GtaIv ? 1.3f : 1), WeaponDial.PictureWidth * icon.Picture.Height / icon.Picture.Width );
				painter.Texture( icon.Picture, Around( at, high * icon.Picture.Width / icon.Picture.Height * part, high * part ), on ? Color.White : new Color( 0.67f, 0.67f, 0.67f ) );
			}
			else if ( spec is not null && shelf?.Lacks( arm.Name ) != false )
				Write( painter, skin, spec.Title, at + new Vector2( 0, 5 * scale ), 11 * scale, Ink.White, on ? Color.White : pale );
			if ( on && In( i ).Length > 1 && skin.Part( WeaponDial.Arrow ) is { } arrow )
				foreach ( var side in new[] { -1, 1 } )
				{
					using var _ = painter.Scope();
					painter.Translate( at + new Vector2( side * 80, 0 ) * scale );
					painter.Rotate( side < 0 ? 180 : 0 );
					painter.Texture( arrow, Around( 0, 24 * scale, 24 * scale ), new Color( 0.75f, 0.05f, 0.05f ) );
				}
			if ( spec is null or { Melee: true } ) continue;
			var (loaded, spare) = Left( arm );
			var (cx, cy) = WeaponDial.Count( place );
			Write( painter, skin, spec.Gun ? $"{loaded}/{spare}" : $"{loaded + spare}", middle + new Vector2( cx, cy + 6 ) * scale, 15 * scale, Ink.Black, Color.White );
		}
		Write( painter, skin, slot == (int)DialSlot.Fists ? "Fists" : Shown( slot )?.Spec?.Title ?? "", middle + new Vector2( 0, 9 * scale ), 19 * scale, Ink.White, Color.White );

		static Rect Around( Vector2 at, float wide, float high ) => new( at.x - wide / 2, at.y - high / 2, wide, high );
		static void Write( Painter painter, HudSkin with, string text, Vector2 at, float tall, Ink ink, Color tint )
		{
			if ( text.Length == 0 ) return;
			if ( with.Writes && Plain( with, ref text ) ) { with.Write( painter, text, new Vector2( at.x - with.Measure( text, tall ) / 2, at.y ), tall, ink, tint ); return; }
			painter.TextStyle = TextStyle.Default.WithSize( tall * 1.3f ).WithBold().WithAlignment( TextFlag.Center ).WithColor( Color.White );
			painter.Text( text, new Rect( at.x - 400, at.y - tall * 1.5f, 800, tall * 2 ) );
		}
	}
}
