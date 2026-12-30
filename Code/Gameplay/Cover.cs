using RageMounts.Core.Animation;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Has the character being played hide behind things. What's there decides how: they stand behind something tall and
/// crouch behind something low, and next to its end they get ready to look round it. From there they lean out to aim, fire
/// without looking, or move along it.
/// </summary>
internal sealed class Cover( RagePawn pawn, RageArms arms, RageGameMount body )
{
	/// <summary>Inches from which they go to it, and inches a second for the last bit.</summary>
	const float Reach = 130, Sliding = 190;
	/// <summary>Seconds to lean out or back in, and between measuring it again.</summary>
	const float Leans = 0.22f, MeasureEvery = 0.12f;
	/// <summary>Inches past its end somebody is who has leaned out, and before it who hasn't.</summary>
	const float Past = 15, Before = 13;
	/// <summary>Something no taller than this can be aimed over by standing up.</summary>
	const float Over = 53;

	enum Doing { Nothing, Coming, Hiding }

	sealed class Part { public RageClip Clip; public float Time, Shown; public bool Still, Once; public float At = -1; }

	Doing doing;
	CoverSpot spot;
	bool left;
	/// <summary>How much of hiding shows, and how far they've leaned out.</summary>
	float shown, outside;
	Vector3 home, outer;
	float measure, pushing, coming, looks = 6, turned;
	int lost;
	/// <summary>Seconds since they last had ground under them.</summary>
	float aloft;
	bool rises, moving;
	readonly List<Part> parts = [];
	readonly List<Layer> layers = [];
	CoverSet set;
	WeaponSpec setFor;
	bool asked;

	/// <summary>Whether they're behind something, or on the way to it.</summary>
	public bool On => doing != Doing.Nothing;
	/// <summary>Which shoulder to look over: -1 is their left one.</summary>
	public float Side => doing == Doing.Hiding && left ? -1 : 1;
	/// <summary>What kind of cover it is, for whoever wants to know.</summary>
	internal CoverKind? Kind => doing == Doing.Hiding ? spot.Kind( left ) : null;
	internal float Outside => outside;
	internal CoverSpot Spot => spot;

	/// <summary>Finds something to hide behind, and goes there. False if there's nothing.</summary>
	/// <param name="move">Which way they're going, or nothing.</param>
	/// <param name="view">Which way they look.</param>
	public bool Take( Vector3 move, Rotation view )
	{
		if ( doing != Doing.Nothing || !pawn.Grounded ) return false;
		Vector3[] ways = move.Length > 0.1f ? [move, view.Forward, pawn.Facing.Forward] : [view.Forward, pawn.Facing.Forward];
		if ( CoverSpot.Find( pawn.GameObject, Reach, ways ) is not { } found ) return false;
		spot = found;
		// Towards the end that's nearer, and otherwise whichever way they look
		var (toLeft, toRight) = (found.End( true ), found.End( false ));
		left = Math.Min( toLeft, toRight ) < 70 && MathF.Abs( toLeft - toRight ) > 6 ? toLeft < toRight : Vector3.Dot( move.Length > 0.1f ? move : view.Forward, found.Along( true ) ) >= 0;
		(doing, coming, outside, lost, pushing, measure, aloft, asked) = (Doing.Coming, 0, 0, 0, 0, 0, 0, false);
		return true;
	}

	public void Leave() { doing = Doing.Nothing; (outside, moving) = (0, false); arms.Blind = false; }

	/// <summary>Lets go of it at once, such as when they're put somewhere else.</summary>
	public void Drop()
	{
		if ( doing == Doing.Nothing && shown <= 0 ) return;
		Leave();
		shown = 0;
		parts.Clear();
		(arms.Leaning, pawn.Actor.Instead) = (0, default);
	}

	/// <summary>Turns what they'd do in the open into what they do behind something.</summary>
	/// <param name="move">Which way the keys say to go across the map, up to one long.</param>
	/// <param name="run">Whether they're in a hurry.</param>
	public Wish Steer( Wish wish, Vector3 move, Rotation view, bool run, float delta )
	{
		if ( doing == Doing.Nothing ) return wish;
		// Stepping off a kerb isn't falling
		aloft = pawn.Grounded ? 0 : aloft + delta;
		if ( wish.Jump || aloft > 0.35f ) { Leave(); return wish; }
		Learn();
		return doing == Doing.Coming ? Come( wish, move, delta ) : Hide( wish, move, view, run, delta );
	}

	Wish Come( Wish wish, Vector3 move, float delta )
	{
		coming += delta;
		var off = (Place( left ) - pawn.WorldPosition).WithZ( 0 );
		// Another key press or a while of not getting there, and it's off
		if ( coming > 1.8f || Vector3.Dot( move, spot.Out ) > 0.6f && coming > 0.25f ) { Leave(); return wish; }
		if ( off.Length < 4 ) { Arrive(); return new( Yaw( left ), 0, !spot.High, false ); }
		if ( off.Length > 46 && coming < 1.2f ) return new( off.EulerAngles.yaw, 2, false, false );
		// The last step takes them down to it
		pawn.Slide( pawn.WorldPosition + off.Normal * Math.Min( off.Length, Sliding * delta ) );
		if ( off.Length < 26 ) { Arrive(); return new( Yaw( left ), 0, !spot.High, false ); }
		return new( off.EulerAngles.yaw, 0, !spot.High, false );
	}

	void Arrive()
	{
		doing = Doing.Hiding;
		(home, outer, turned, looks) = (pawn.WorldPosition, pawn.WorldPosition, Turned(), 4 + Game.Random.Float( 0, 5 ));
		Rest( 0.2f );
	}

	/// <summary>Where they'd be behind it, with room to look round its end.</summary>
	Vector3 Place( bool side ) => spot.Stand + spot.Along( side ) * (spot.End( side ) < CoverSpot.AtEdge + 6 ? spot.End( side ) - Before : 0);
	float Yaw( bool side ) => spot.Along( side ).EulerAngles.yaw;
	/// <summary>How far they're turned from having their back to it, in degrees. They never turn through it.</summary>
	float Turned() => Math.Clamp( Degrees.Wrap( pawn.Yaw - spot.Out.EulerAngles.yaw ), -100, 100 );

	Wish Hide( Wish wish, Vector3 move, Rotation view, bool run, float delta )
	{
		var kind = spot.Kind( left );
		var low = !spot.High;
		var away = Vector3.Dot( move, spot.Out );
		pushing = away > 0.55f && outside <= 0 ? pushing + delta : 0;
		if ( pushing > 0.16f ) { Leave(); return wish; }

		// Firing without taking aim is done round the corner, if their game has them do that
		var pointing = wish.Face is not null;
		arms.Blind = pointing && !arms.Aiming && outside <= 0 && set?[kind]?.Blind is not null && (kind.Edge || low);
		if ( pointing && !arms.Blind )
		{
			if ( outside <= 0 ) Choose( view );
			outside = Math.Min( 1, outside + delta / Leans );
			moving = false;
			Lean();
			Show( 0, delta );
			return new( wish.Yaw, 0, low && !rises, false, wish.Face );
		}
		if ( outside > 0 )
		{
			outside = Math.Max( 0, outside - delta / Leans );
			Lean();
			Show( 1, delta );
			turned = Turned();
			return new( Yaw( left ), 0, low, false );
		}

		// Along it, but not past its end
		var sideways = Vector3.Dot( move, spot.Along( true ) );
		var was = left;
		if ( !arms.Blind && MathF.Abs( sideways ) > 0.35f ) left = sideways > 0;
		moving = !arms.Blind && MathF.Abs( sideways ) > 0.35f && spot.End( left ) > Before + 5 && spot.Room( left ) > 14;
		home = pawn.WorldPosition;
		if ( (measure -= delta) <= 0 || moving && measure < MeasureEvery * 0.4f )
		{
			measure = MeasureEvery;
			// They keep to its surface, whichever way that bends
			if ( CoverSpot.Measure( pawn.GameObject, home, -spot.Out, CoverSpot.Gap + 30, CoverSpot.LeastTop - 5 ) is { } now ) (spot, lost) = (now, 0);
			else if ( !moving && spot.Still( pawn.GameObject ) ) lost = 0;
			else if ( ++lost > 3 ) { Leave(); return wish; }
		}
		var from = spot.Out * (CoverSpot.Gap - Vector3.Dot( home - spot.At, spot.Out ));
		if ( !moving && spot.End( left ) < CoverSpot.AtEdge + 6 ) from += spot.Along( left ) * (spot.End( left ) - Before - Vector3.Dot( home - spot.At, spot.Along( left ) ));
		pawn.Slide( home + from.WithZ( 0 ) * Math.Min( 1, delta * 9 ) );

		if ( moving )
		{
			Show( 0, delta );
			turned = Turned();
			return new( Yaw( left ), run ? 2 : 1, !spot.High, false );
		}
		// Round to the other side of it with their back to it
		if ( was != left || shown < 0.05f && MathF.Abs( turned ) < 80 ) turned = Turned();
		turned = Math.Clamp( left ? -90 : 90, turned - 460 * delta, turned + 460 * delta );
		pawn.Motion.Yaw = Degrees.Wrap( spot.Out.EulerAngles.yaw + turned );
		Rest( 0.18f );
		Show( 1, delta );
		return new( pawn.Motion.Yaw, 0, !spot.High, false );
	}

	/// <summary>Works out where to go to see what they're aiming at.</summary>
	void Choose( Rotation view )
	{
		home = outer = pawn.WorldPosition;
		rises = false;
		// Whatever is on this side of it needs no leaning out
		if ( Vector3.Dot( view.Forward.WithZ( 0 ).Normal, spot.Out ) > 0.3f ) { rises = true; return; }
		if ( spot.Top <= Over ) { rises = true; return; }
		// Looking to one side of it, that's the side to come out on, if it ends there
		var wanted = Vector3.Dot( view.Forward, spot.Along( true ) ) is var way && MathF.Abs( way ) > 0.35f ? way > 0 : left;
		if ( spot.End( wanted ) > 60 ) wanted = !wanted;
		if ( spot.End( wanted ) > 60 ) { rises = true; return; }
		left = wanted;
		var to = spot.Stand + spot.Along( left ) * (spot.End( left ) + Past);
		// As far as there's room for them
		var tr = pawn.Scene.Trace.Ray( home + Vector3.Up * 30, to.WithZ( home.z ) + Vector3.Up * 30 ).Radius( 10 ).IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger", "player", "ragefolk", WorldDoors.Tag ).Run();
		outer = (tr.EndPosition - Vector3.Up * 30).WithZ( home.z );
		rises = spot.High;
	}

	void Lean()
	{
		var share = outside * outside * (3 - 2 * outside);
		var to = Vector3.Lerp( home, outer, share );
		pawn.Slide( to.WithZ( pawn.WorldPosition.z ) );
	}

	// ---- How it looks

	/// <summary>Reads what they do with what's in their hands, on another thread.</summary>
	void Learn()
	{
		var spec = arms.Holding;
		if ( asked && spec == setFor ) return;
		(asked, setFor) = (true, spec);
		_ = Read();
		async Task Read()
		{
			var found = await GameTask.RunInThreadAsync( () => body.CoverOf( spec ) );
			if ( pawn.IsValid() && setFor == spec ) set = found;
		}
	}

	/// <summary>Has them wait there, look round now and then, or fire.</summary>
	void Rest( float fade )
	{
		if ( set?[spot.Kind( left )] is not { } moves ) return;
		var now = parts.Count == 0 ? null : parts[^1];
		if ( arms.Blind ) { if ( now?.Clip != moves.Blind || now.Once ) Play( new() { Clip = moves.Blind, At = moves.BlindAt } ); return; }
		if ( now is { Once: true } && now.Clip == moves.Look && now.Time < now.Clip.Duration - 0.25f ) return;
		if ( looks <= 0 && moves.Look is not null && shown > 0.95f ) { looks = 7 + Game.Random.Float( 0, 9 ); Play( new() { Clip = moves.Look, Once = true } ); return; }
		if ( now is null || now.Once || now.At >= 0 || now.Clip != moves.Rest ) Play( new() { Clip = moves.Rest, Still = moves.Still } );
		void Play( Part part )
		{
			part.Shown = parts.Count == 0 || shown <= 0.01f ? 1 : 0;
			if ( part.Shown >= 1 ) parts.Clear();
			parts.Add( part );
			if ( parts.Count > 4 ) parts.RemoveAt( 0 );
		}
	}

	/// <summary>Moves on how much of it shows, and what does.</summary>
	void Show( float wanted, float delta )
	{
		// Until it's been read there's nothing to show, and they stand or crouch as they do anywhere
		if ( set is not { Works: true } ) wanted = 0;
		shown = wanted > shown ? Math.Min( wanted, shown + delta / 0.2f ) : Math.Max( wanted, shown - delta / 0.16f );
		if ( wanted > 0 && shown > 0.9f ) looks -= delta;
		layers.Clear();
		var rest = 1f;
		for ( var i = parts.Count - 1; i >= 0; i-- )
		{
			var part = parts[i];
			part.Shown = Math.Min( 1, part.Shown + delta / 0.18f );
			part.Time += delta;
			var length = part.Clip.Duration;
			var time = part.At >= 0 ? part.At * length : part.Still ? 0 : part.Once ? Math.Min( part.Time, length ) : part.Time % Math.Max( 0.03f, length );
			var share = i == 0 ? rest : rest * (part.Shown * part.Shown * (3 - 2 * part.Shown));
			rest -= share;
			if ( share > 0.001f ) layers.Add( new( part.Clip, time, share, false, body.Game == Core.Graphics.RageGame.GtaV ? part.Clip.Facing( body.Axes ) : 0 ) );
			if ( part.Shown >= 1 && i > 0 ) { parts.RemoveRange( 0, i ); break; }
		}
		var smooth = shown * shown * (3 - 2 * shown);
		(arms.Leaning, pawn.Actor.Instead) = (smooth, (layers, smooth));
	}

	/// <summary>Goes on with getting up from it, once they've left.</summary>
	public void Fade( float delta )
	{
		if ( doing == Doing.Hiding || shown <= 0 ) return;
		Show( 0, delta );
		if ( shown <= 0 ) parts.Clear();
	}
}
