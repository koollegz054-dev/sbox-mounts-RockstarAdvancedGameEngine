using System;
using System.Collections.Generic;
using System.Linq;

namespace RageMounts.Core.Animation;

/// <summary>What an animal can do: standing, eating, and a few ways of getting along from a walk to a gallop. Only Red Dead has any.</summary>
internal sealed class AnimalMoves
{
	public Stride Stand { get; private init; }
	public Stride Eat { get; private init; }
	/// <summary>Slowest first. An animal can have fewer than four.</summary>
	public Stride[] Gaits { get; private init; } = [];
	/// <summary>Taking off, being in the air and coming down, from a run. Nothing for those that can't jump.</summary>
	public Stride[] Jump { get; private init; } = [];
	public Stride Rear { get; private init; }

	/// <summary>The animation files to look in for an animal, by its model's name, best first. Empty for people.</summary>
	public static string[] Files( string model )
	{
		foreach ( var (start, files) in Kinds ) if ( model.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ) return files;
		return [];
	}

	/// <summary>Whether a model is an animal, going by its name.</summary>
	public static bool Is( string model ) => Files( model ).Length > 0;
	public static bool IsHorse( string model ) => Files( model ) is [ "horse", ..];

	static readonly (string Start, string[] Files)[] Kinds =
	[
		("horse", ["horse"]), ("mule", ["horse"]), ("saddlehorse", ["horse"]), ("unicorn", ["horse"]),
		("cow", ["cow", "bull", "horse"]), ("bull", ["bull", "cow", "horse"]), ("buffalo", ["buffalo", "bull", "horse"]),
		("dog", ["streetdog", "dog", "wolf"]), ("collie", ["streetdog", "dog", "wolf"]), ("lab0", ["streetdog", "dog", "wolf"]),
		("wolf", ["wolf"]), ("coyote", ["coyote", "wolf"]), ("fox", ["fox", "coyote", "wolf"]),
		("deer", ["deer"]), ("buck", ["deer"]), ("elk", ["elk", "deer"]), ("goat", ["goat"]), ("rambighorn", ["goat", "deer"]), ("sheep", ["sheep", "goat"]),
		("pig", ["pig"]), ("boar", ["boar", "pig"]), ("chicken", ["chicken"]), ("rooster", ["chicken"]),
		("bear", ["bear"]), ("cougar", ["cougar"]), ("bobcat", ["cougar"]), ("supercougar", ["cougar"]),
		("rabbit", ["rabbit"]), ("jackalope", ["rabbit"]), ("raccoon", ["raccoon", "fox"]), ("skunk", ["skunk", "raccoon"]), ("armadillo", ["armadillo"]), ("beaver", ["beaver"])
	];

	/// <summary>Whether an animation is one of those that could be used, going by its name.</summary>
	public static bool Wanted( string name ) => Endings.Any( x => name.EndsWith( x, StringComparison.OrdinalIgnoreCase ) );

	static readonly string[] Standing = ["_nor_stn_idl_base", "_nor_stn", "_stn_nor", "_mel_stn", "_grd_stn", "_nor_stn_idl", "_stn_idl", "_nor_stn_idl_slp", "_stn"];
	static readonly string[] Eating = ["_idl_bdy_grz_mid", "_stn_grz_mid", "_grz_01_sub_main", "_nor_grz_a_mid", "_grd_stn_eat_pek", "_stn_idl_eat"];
	static readonly string[][] Going =
	[
		["_nor_for_wlk", "_mel_for_wlk", "_grd_for_wlk", "_for_wlk"],
		["_nor_for_jog", "_grd_for_jog", "_cyt_for_jog", "_for_jog"],
		["_nor_rgt_for_run", "_nor_lft_for_run", "_nor_for_run", "_grd_for_run", "_for_run"],
		["_nor_rgt_for_spr", "_nor_lft_for_spr", "_nor_for_spr", "_grd_for_spr", "_for_spr", "_nor_for_crg"]
	];
	static readonly string[] Jumping = ["_run_for_jmp_lch", "_run_for_jmp_air", "_run_for_jmp_lnd"];
	const string Rearing = "_nor_stn_rup";
	static readonly string[] Endings = [.. Standing, .. Eating, .. Going.SelectMany( x => x ), .. Jumping, Rearing];

	/// <param name="files">The animations in each of <see cref="Files"/>.</param>
	/// <param name="fits">Whether an animation is for something with this one's bones.</param>
	public static AnimalMoves Build( RageAxes axes, IReadOnlyList<List<RageClip>> files, Func<RageClip, bool> fits )
	{
		Stride Find( string[] endings, bool airborne = false )
		{
			foreach ( var clips in files )
				foreach ( var ending in endings )
					if ( clips.FirstOrDefault( x => (x.Name.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) || x.Aliases.Any( a => a.Name.EndsWith( ending, StringComparison.OrdinalIgnoreCase ) )) && fits( x ) ) is { Duration: > 0 } clip )
						return new Stride( clip, axes ) { Airborne = airborne };
			return null;
		}
		var gaits = new List<Stride>();
		// Each has to be quicker than the last, and some are made on the spot
		foreach ( var endings in Going ) if ( Find( endings ) is { Speed: > 5 } gait && (gaits.Count == 0 || gait.Speed > gaits[^1].Speed * 1.15f) ) gaits.Add( gait );
		var jump = Jumping.Select( x => Find( [x] ) ).ToArray();
		return new AnimalMoves { Stand = Find( Standing ), Eat = Find( Eating ), Gaits = [.. gaits], Jump = jump.All( x => x is not null ) ? jump : [], Rear = Find( [Rearing] ) };
	}
}

/// <summary>
/// An animal getting about: it speeds up and slows down as something that heavy would, changes its step to suit, and turns
/// more tightly the slower it goes.
/// </summary>
internal sealed class AnimalMotion( AnimalMoves moves, int seed = 0 )
{
	sealed class Part { public Stride Loop, Once; public int Gait = -1; public float Time, Shown, Fade; }
	readonly List<Part> parts = [];
	readonly Random random = new( seed );
	float still, next = 4;

	public AnimalMoves Moves => moves;
	/// <summary>Inches a second.</summary>
	public float Speed { get; private set; }
	public float Yaw { get; set; }
	/// <summary>Degrees a second, to the left.</summary>
	public float Turning { get; private set; }
	public float Top => moves.Gaits.Length == 0 ? 0 : moves.Gaits[^1].Speed;
	/// <summary>Which of the gaits it's in, or -1.</summary>
	public int Gait => Now?.Gait ?? -1;
	/// <summary>How far through its step it is, from 0 to 1, and how fast that goes, so a rider can keep time with it.</summary>
	public float Phase => Now is not { Loop: { } loop } part ? 0 : part.Time / loop.Duration;
	public Stride Playing => Now?.Once ?? Now?.Loop;
	public bool Leaping => Now?.Once is not null && Now.Once != moves.Rear && Now.Once != moves.Eat;
	/// <summary>Whether it's through with what it was only doing once.</summary>
	public bool Done => Now is not { Once: { } once } part || part.Time >= once.Duration;
	Part Now => parts.Count == 0 ? null : parts[^1];

	/// <summary>How fast each gait goes. A pace of 1 is the slowest, with everything between.</summary>
	public float SpeedOf( float pace )
	{
		var gaits = moves.Gaits;
		if ( gaits.Length == 0 || pace <= 0 ) return 0;
		// Whatever it hasn't got is made up from the rest
		var at = Math.Clamp( (pace - 1) * (gaits.Length - 1) / 3f, 0, gaits.Length - 1 );
		var low = (int)at;
		return low + 1 >= gaits.Length ? gaits[^1].Speed : gaits[low].Speed + (gaits[low + 1].Speed - gaits[low].Speed) * (at - low);
	}

	public void Reset( float yaw ) { (Yaw, Speed, Turning) = (yaw, 0, 0); parts.Clear(); }

	/// <param name="speed">How fast it should be going.</param>
	/// <param name="yaw">Which way it should be heading.</param>
	/// <param name="hard">How quickly to do as it's told, where 1 is with someone's heels in its sides.</param>
	/// <param name="idle">Whether it may eat something when left standing.</param>
	public void Advance( float delta, float speed, float yaw, float hard = 1, bool idle = true )
	{
		if ( parts.Count == 0 ) Play( new Part { Loop = moves.Stand ?? moves.Gaits.FirstOrDefault() }, 0 );
		var change = (speed > Speed ? 200 : 330) * hard;
		Speed += Math.Clamp( speed - Speed, -change * delta, change * delta );
		if ( speed == 0 && Speed < 6 ) Speed = 0;

		var apart = Degrees.Wrap( yaw - Yaw );
		// A walk turns on the spot, a gallop in a wide circle
		var most = Speed < 5 && speed == 0 ? 0 : 150f / (1 + Speed / 190);
		var turn = Math.Clamp( apart * 3.2f, -most, most );
		Turning += (turn - Turning) * Math.Min( 1, delta * 7 );
		Yaw = Degrees.Wrap( Yaw + Turning * delta );

		foreach ( var part in parts )
		{
			part.Shown = Math.Min( 1, part.Shown + delta / part.Fade );
			var stride = part.Once ?? part.Loop;
			if ( stride is null ) continue;
			var rate = part.Gait >= 0 && stride.Speed > 1 ? Math.Clamp( Math.Max( Speed, MathF.Abs( Turning ) * 0.35f ) / stride.Speed, 0.35f, 1.7f ) : 1;
			part.Time += delta * rate;
			if ( part.Loop is not null && part.Once is null ) part.Time %= part.Loop.Duration;
		}
		for ( var i = parts.Count - 1; i > 0; i-- ) if ( parts[i].Shown >= 1 ) { parts.RemoveRange( 0, i ); break; }

		if ( Now.Once is { } once )
		{
			if ( Leaping || Now.Time < once.Duration - 0.2f ) return;
			Step( 0.25f );
			return;
		}
		Step( 0.3f );
		still = Speed == 0 && Turning * Turning < 4 ? still + delta : 0;
		if ( idle && still > next && moves.Eat is not null ) { Play( new Part { Once = moves.Eat }, 0.6f ); (still, next) = (0, 5 + random.NextSingle() * 14); }
	}

	/// <summary>Goes over to whichever step suits its speed.</summary>
	void Step( float fade )
	{
		var gaits = moves.Gaits;
		var moving = Math.Max( Speed, MathF.Abs( Turning ) > 12 ? 20 : 0 );
		var wanted = -1;
		if ( moving > 8 && gaits.Length > 0 )
		{
			wanted = 0;
			for ( var i = 1; i < gaits.Length; i++ )
			{
				// The step changes a bit above halfway going up, and a bit below coming down
				var border = gaits[i - 1].Speed + (gaits[i].Speed - gaits[i - 1].Speed) * (Now.Gait >= i ? 0.42f : 0.58f);
				if ( moving > border ) wanted = i;
			}
		}
		if ( Now.Once is null && wanted == Now.Gait ) return;
		var phase = Now.Gait >= 0 ? Phase : 0;
		Play( wanted < 0 ? new Part { Loop = moves.Stand ?? gaits.FirstOrDefault() } : new Part { Loop = gaits[wanted], Gait = wanted, Time = phase * gaits[wanted].Duration }, fade );
	}

	/// <summary>Plays one of its animations once: <see cref="AnimalMoves.Rear"/>, or part of a jump.</summary>
	public void Once( Stride stride, float fade = 0.12f ) { if ( stride is not null ) Play( new Part { Once = stride }, fade ); }
	public void Land() { if ( Now?.Once is not null ) Step( 0.15f ); }

	void Play( Part part, float fade )
	{
		part.Fade = Math.Max( 0.001f, fade );
		part.Shown = parts.Count == 0 || fade <= 0 ? 1 : 0;
		parts.Add( part );
		if ( parts.Count > 4 ) parts.RemoveAt( 0 );
	}

	/// <summary>What to play, and how much of each. Adds up to one.</summary>
	public void Collect( List<Layer> layers )
	{
		layers.Clear();
		var left = 1f;
		for ( var i = parts.Count - 1; i >= 0 && left > 0.001f; i-- )
		{
			var part = parts[i];
			var share = i == 0 ? left : left * part.Shown * part.Shown * (3 - 2 * part.Shown);
			left -= share;
			if ( (part.Once ?? part.Loop) is not { } stride || share <= 0.001f ) continue;
			var time = Math.Clamp( part.Time, 0, stride.Duration );
			layers.Add( new( stride.Clip, stride.From + time, share, stride.Airborne, stride.Heading( time ) ) );
		}
	}
}
