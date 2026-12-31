using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Animation;

/// <summary>
/// One piece of a movement animation, measured. Everyone in these games is carried by their animations, so this is how far
/// it takes them, how much it turns them, and where in their step they start and end it.
/// </summary>
internal sealed class Stride
{
	const float Rate = 30;

	public RageClip Clip { get; }
	/// <summary>The part of the animation this is, in seconds. Some hold several.</summary>
	public float From { get; }
	public float Duration { get; }
	/// <summary>Whether to leave out the height it carries them to, because gravity takes care of that.</summary>
	public bool Airborne { get; init; }
	/// <summary>For one that goes round but doesn't end quite as it begins, how long it takes to ease from one into the other. The animation goes on for at least that long.</summary>
	public float Seam { get; init; }
	/// <summary>Inches a second, on average.</summary>
	public float Speed { get; }
	/// <summary>Degrees it turns them by, to the left if it's more than nothing.</summary>
	public float Turn => turned[^1];
	/// <summary>How far through a pair of steps they are, all along it. Zero to one, and the same for every way of moving.</summary>
	float[] cycles = [0];
	/// <summary>For the ones that repeat, how far their own beginning is from the beginning of a pair of steps.</summary>
	public float Shift { get; private set; }

	public RageAxes Axes { get; }

	readonly (float X, float Y)[] path;
	readonly float[] turned;
	/// <summary>Which way they're heading where this starts, going by the whole animation.</summary>
	readonly float heading;

	public Stride( RageClip clip, RageAxes axes, float from = 0, float to = float.MaxValue )
	{
		(Clip, From, Duration, Axes) = (clip, from, Math.Max( 0.03f, Math.Min( to, clip.Duration ) - from ), axes);
		var count = (int)MathF.Ceiling( Duration * Rate ) + 1;
		(path, turned) = (new (float, float)[count], new float[count]);
		var last = 0f;
		RVec3 start = default;
		for ( var i = 0; i < count; i++ )
		{
			var time = From + Math.Min( i / Rate, Duration );
			var place = axes.Position( clip.Position( TrackId.MoverPosition, 0, time ) ?? default );
			var yaw = Yaw( axes.Rotation( clip.Rotation( TrackId.MoverRotation, 0, time ) ?? RQuat.Identity ) );
			if ( i == 0 ) (start, last) = (place, yaw);
			path[i] = (place.X - start.X, place.Y - start.Y);
			// Half turns come out as either way round, so follow it a little at a time
			turned[i] = (i == 0 ? 0 : turned[i - 1]) + Degrees.Wrap( yaw - last );
			last = yaw;
		}
		float YawAt( float time ) => Yaw( axes.Rotation( clip.Rotation( TrackId.MoverRotation, 0, time ) ?? RQuat.Identity ) );
		// When an animation begins with somebody turned, in GTA IV that's part of how they stand: Niko's hips are at an angle
		// to where he's heading, and half of that is kept with his travel. In RDR1 it's the way they were facing before they
		// turn to go ahead, so there it's taken off.
		heading = Degrees.Wrap( YawAt( From ) - (axes == RageAxes.ZUp && !clip.Loose ? YawAt( 0 ) : 0) );
		for ( var i = 0; i < count; i++ ) path[i] = Degrees.Turn( path[i], -heading );
		Speed = MathF.Sqrt( path[^1].X * path[^1].X + path[^1].Y * path[^1].Y ) / Duration;
	}

	static float Yaw( RQuat q ) => MathF.Atan2( 2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z) ) * 180 / MathF.PI;

	(int, float) At( float time )
	{
		var frame = Math.Clamp( time, 0, Duration ) * Rate;
		var index = Math.Min( (int)frame, path.Length - 2 );
		// The last step can be a short one
		var length = Math.Min( 1, Duration * Rate - index );
		return (index, length <= 0 ? 1 : Math.Min( 1, (frame - index) / length ));
	}

	public float TurnedBy( float time )
	{
		var (i, t) = At( time );
		return turned[i] + (turned[i + 1] - turned[i]) * t;
	}

	/// <summary>
	/// How much of the turn in the animation has gone into the way they're heading. The rest is how they stand and lean.
	/// </summary>
	public float Heading( float time ) => heading + TurnedBy( time );

	/// <summary>How far it carries them between two moments, ahead and to the left of the way they're facing at the first.</summary>
	public (float X, float Y) Moved( float from, float to )
	{
		(float X, float Y) Place( float time )
		{
			var (i, t) = At( time );
			return (path[i].X + (path[i + 1].X - path[i].X) * t, path[i].Y + (path[i + 1].Y - path[i].Y) * t);
		}
		var (a, b) = (Place( from ), Place( to ));
		return Degrees.Turn( (b.X - a.X, b.Y - a.Y), -TurnedBy( from ) );
	}

	public float CycleAt( float time )
	{
		var i = Math.Clamp( time / Duration, 0, 1 ) * (cycles.Length - 1);
		var a = (int)i;
		return a + 1 >= cycles.Length ? cycles[^1] : Cycles.Wrap( cycles[a] + Cycles.Apart( cycles[a], cycles[a + 1] ) * (i - a) );
	}
	public float Enter => cycles[0];
	public float Leave => cycles[^1];

	/// <summary>Lines this up with the one that steps are counted by, when both repeat.</summary>
	/// <param name="lifted">Whether to go by which foot is higher, for steps to the side. Otherwise it's by which is further ahead.</param>
	public void Align( Stride with, Legs legs, bool lifted = false )
	{
		const int steps = 48;
		var (mine, theirs) = (Split( this ), Split( with ));
		var best = float.MinValue;
		for ( var shift = 0; shift < steps; shift++ )
		{
			var sum = 0f;
			for ( var i = 0; i < steps; i++ ) sum += mine[i] * theirs[(i + shift) % steps];
			if ( sum > best ) (best, Shift) = (sum, shift / (float)steps);
		}

		// How far ahead the left foot is, which goes back and forth once in every pair of steps
		float[] Split( Stride stride )
		{
			var values = new float[steps];
			for ( var i = 0; i < steps; i++ )
			{
				var (left, right) = legs.Feet( stride.Clip, stride.From + stride.Duration * i / steps );
				values[i] = lifted ? left.Z - right.Z : left.X - right.X;
			}
			var (low, high) = (values.Min(), values.Max());
			for ( var i = 0; i < steps; i++ ) values[i] = high - low < 0.01f ? 0 : (values[i] - (low + high) / 2) / (high - low);
			return values;
		}
	}

	/// <summary>Works out where in their step somebody is, all along this, from where their feet are and which way those are going.</summary>
	public void Match( Stride loop, Legs legs )
	{
		if ( loop is null ) return;
		const int steps = 40;
		var known = new float[steps][];
		for ( var i = 0; i < steps; i++ ) known[i] = Stance( loop, loop.Duration * i / steps, repeats: true );
		cycles = new float[Math.Max( 2, (int)MathF.Ceiling( Duration * 10 ) + 1 )];
		for ( var i = 0; i < cycles.Length; i++ )
		{
			var stance = Stance( this, Duration * i / (cycles.Length - 1), repeats: false );
			var (best, least) = (0, float.MaxValue);
			for ( var k = 0; k < steps; k++ )
			{
				var off = 0f;
				for ( var n = 0; n < stance.Length; n++ ) off += (stance[n] - known[k][n]) * (stance[n] - known[k][n]);
				if ( off < least ) (best, least) = (k, off);
			}
			cycles[i] = Cycles.Wrap( best / (float)steps + loop.Shift );
		}

		float[] Stance( Stride of, float time, bool repeats )
		{
			const float gap = 1 / 20f, weight = 0.06f;
			var next = time + gap;
			var before = time;
			if ( repeats ) next %= of.Duration;
			else if ( next > of.Duration ) (before, next) = (Math.Max( 0, of.Duration - gap ), of.Duration);
			var (l, r) = legs.Feet( of.Clip, of.From + time );
			var (l0, r0) = legs.Feet( of.Clip, of.From + before );
			var (l1, r1) = legs.Feet( of.Clip, of.From + next );
			var scale = weight / Math.Max( 0.01f, repeats ? gap : next - before );
			return [l.X, l.Z, r.X, r.Z, (l1.X - l0.X) * scale, (l1.Z - l0.Z) * scale, (r1.X - r0.X) * scale, (r1.Z - r0.Z) * scale];
		}
	}
}

internal static class Degrees
{
	/// <summary>The same angle between -180 and 180.</summary>
	public static float Wrap( float degrees )
	{
		degrees %= 360;
		return degrees > 180 ? degrees - 360 : degrees <= -180 ? degrees + 360 : degrees;
	}

	public static (float X, float Y) Turn( (float X, float Y) v, float degrees )
	{
		var (sin, cos) = MathF.SinCos( degrees * MathF.PI / 180 );
		return (v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
	}
}

internal static class Cycles
{
	public static float Wrap( float cycle ) => cycle - MathF.Floor( cycle );
	/// <summary>How far on the second is from the first, the short way round. Minus a half to a half.</summary>
	public static float Apart( float from, float to ) => Wrap( to - from + 0.5f ) - 0.5f;
}

/// <summary>A jump's three parts, and how fast it leaves the ground in inches a second.</summary>
internal sealed record Leap( Stride Launch, Stride Air, Stride Land, float Up );

/// <summary>What someone has in their hands, which decides how they walk.</summary>
internal enum Carry { Nothing, Pistol, Long, Heavy, Thrown }

/// <summary>
/// Going any way while facing another. Each game has an animation for every eighth of a turn, and anything between is two
/// of them at once.
/// </summary>
/// <param name="Walks">Which way each goes, in degrees to the left of ahead.</param>
/// <param name="Left">Turning on the spot, to the left and to the right. Either can be missing.</param>
internal sealed record AimMoves( Stride Idle, (float Way, Stride Stride)[] Walks, (float Way, Stride Stride)[] Runs, Stride Left, Stride Right )
{
	/// <summary>How fast each pace goes, for the odd animation that doesn't say how far it carries them.</summary>
	readonly float walking = Usual( Walks ), running = Usual( Runs );
	static float Usual( (float Way, Stride Stride)[] ways ) => ways.Length == 0 ? 0 : ways.Select( x => x.Stride.Speed ).Order().ElementAt( ways.Length / 2 );

	/// <summary>Lines up all of their steps, by which foot is off the ground when.</summary>
	public void Measure( Legs legs )
	{
		if ( Walks.Length == 0 ) return;
		foreach ( var (_, stride) in Walks.Skip( 1 ).Concat( Runs ) ) stride.Align( Walks[0].Stride, legs, lifted: true );
	}

	/// <summary>What to play to go one way. Adds up to one.</summary>
	/// <param name="ahead">How much of a walk ahead, up to two, which is running.</param>
	/// <param name="left">The same to the left.</param>
	public void Blend( float ahead, float left, List<(Stride Stride, float Share, float X, float Y)> into )
	{
		into.Clear();
		var pace = Math.Min( 2, MathF.Sqrt( ahead * ahead + left * left ) );
		if ( pace < 1 || Walks.Length == 0 ) into.Add( (Idle, Walks.Length == 0 ? 1 : 1 - pace, 0, 0) );
		if ( pace < 0.01f ) return;
		var way = MathF.Atan2( left, ahead ) * 180 / MathF.PI;
		var run = Runs.Length == 0 ? 0 : Math.Clamp( pace - 1, 0, 1 );
		var share = Math.Min( 1, pace );
		Add( Walks, walking, share * (1 - run) );
		Add( Runs, running, share * run );

		void Add( (float Way, Stride Stride)[] ways, float usual, float whole )
		{
			if ( whole <= 0.001f || ways.Length == 0 ) return;
			// The nearest on either side of it
			var (a, b) = (ways[0], ways[0]);
			float under = float.MaxValue, over = float.MaxValue;
			foreach ( var each in ways )
			{
				var off = Degrees.Wrap( each.Way - way );
				if ( off <= 0 && -off < under ) (a, under) = (each, -off);
				if ( off >= 0 && off < over ) (b, over) = (each, off);
			}
			if ( under == float.MaxValue ) (a, under) = (b, over);
			if ( over == float.MaxValue ) (b, over) = (a, under);
			var mix = under + over < 0.01f ? 0 : under / (under + over);
			One( a, whole * (1 - mix), usual );
			if ( mix > 0 ) One( b, whole * mix, usual );
		}
		void One( (float Way, Stride Stride) of, float part, float usual )
		{
			if ( part <= 0.001f ) return;
			// All of a pace go about as fast, so one that hardly moves was only never finished
			var speed = of.Stride.Speed < usual * 0.4f ? usual : of.Stride.Speed;
			var (x, y) = Degrees.Turn( (speed, 0), of.Way );
			into.Add( (of.Stride, part, x, y) );
		}
	}
}

/// <summary>Everything one kind of person can do on foot, by what it's for instead of by what their game calls it.</summary>
internal sealed class MoveSet
{
	public Stride Idle { get; private init; }
	/// <summary>Walking, running and sprinting.</summary>
	public Stride[] Gaits { get; private init; } = [];
	/// <summary>Setting off, for each of those. Ahead, to either side and turning right round.</summary>
	public Stride[][] Starts { get; private init; } = [];
	public Stride[][] Stops { get; private init; } = [];
	/// <summary>Turning round without stopping first, for each of those.</summary>
	public Stride[][] Turns { get; private init; } = [];
	/// <summary>From standing, walking and running.</summary>
	public Leap[][] Leaps { get; private init; } = [];
	public Stride Fall { get; private init; }
	/// <summary>Landing after a long way down, and rolling out of it.</summary>
	public Stride HardLanding { get; private init; }
	public Stride Roll { get; private init; }
	/// <summary>What they do when left standing.</summary>
	public Stride[] Fidgets { get; private init; } = [];
	/// <summary>How long they stand still before the next of those, with one as nine seconds and up to fourteen more.</summary>
	public float Restless { get; private init; } = 1;
	/// <summary>All of it again, crouched. Null if they can't.</summary>
	public MoveSet Crouched { get; private init; }
	/// <summary>Moving any way while facing another, for when they're aiming at something. Null if they can't.</summary>
	public AimMoves Aim { get; private init; }
	/// <summary>What there wasn't an animation for.</summary>
	public List<string> Missing { get; } = [];

	/// <summary>Animation files with everything in them, best first, and what the names in each start with.</summary>
	/// <param name="style">What GTA IV's or V's list of people says this one moves like.</param>
	/// <param name="carry">What they have in their hands.</param>
	public static (string File, string Prefix)[] Files( RageGame game, string style, bool woman, bool lead, Carry carry = Carry.Nothing ) => game == RageGame.Rdr2 ? [] : game == RageGame.GtaV ? Five( style, woman ) : carry != Carry.Nothing ? Armed( game, style, woman, carry ) : game == RageGame.GtaIv
		? [.. new[] { style, woman ? "move_f@generic" : null, !lead ? "move_m@generic" : null, "move_player", "jump_std", "climb_std", "playidles_std" }.Where( x => !string.IsNullOrEmpty( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (x, "") )]
		: woman ? [("fema", "fema_"), ("fema_idl0", "fema_"), ("gent", "gent_")]
		: lead ? [("gent", "gent_"), ("gent_idl0", "gent_")] : [("gped", "gped_"), ("gped_idl0", "gped_"), ("gent", "gent_")];

	/// <summary>In GTA V a weapon is only something for the arms to do on top of this.</summary>
	static (string File, string Prefix)[] Five( string style, bool woman ) =>
		[.. new[] { style, woman ? "move_f@generic" : null, "move_m@generic", "move_jump", "move_fall" }.Where( x => !string.IsNullOrEmpty( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (x, "") )];

	/// <summary>Those with a weapon in hand come first, and whatever they don't have is done as without one.</summary>
	static (string File, string Prefix)[] Armed( RageGame game, string style, bool woman, Carry carry ) =>
	[
		.. game == RageGame.GtaIv ? new[] { (carry switch { Carry.Long => "move_rifle", Carry.Heavy => "move_rpg", _ => null }, "") }
			: carry == Carry.Long ? [("rfl_base", "gent_"), ("rfl", "gent_"), ("rfl_crc", "gent_")] : carry == Carry.Thrown ? [("dyn_base", "gent_")] : [("ptl_base", "gent_"), ("ptl", "gent_"), ("ptl_crc", "gent_")],
		.. Files( game, style, woman, game == RageGame.Rdr1 )
	];

	/// <summary>Whether an animation is one of those that could be used, going by its name. RDR1 keeps hundreds of others with them.</summary>
	public static bool Wanted( RageGame game, string name, Carry carry = Carry.Nothing ) => game == RageGame.Rdr2 ? !name.EndsWith( "_add" ) && !name.EndsWith( "_ref" ) && !name.StartsWith( "turn_" ) : game != RageGame.Rdr1
		|| (Is( name, "hnd" ) || carry == Carry.Long && Is( name, "rfl" ) || carry == Carry.Pistol && Is( name, "ptl" ) || carry == Carry.Thrown && Is( name, "dyn" )) && !name.EndsWith( "_sub" ) && !name.EndsWith( "__subtract" ) && !name.EndsWith( "_add" ) && (name.EndsWith( "_stn_mid_for_fir" ) || !Rest.Any( name.Contains ));
	static bool Is( string name, string what ) => name.Contains( $"_nor_{what}_" ) || name.Contains( $"_crc_{what}_" );
	/// <summary>Animations with a gun in hand that aren't about getting anywhere.</summary>
	static readonly string[] Rest = ["_col_", "_coh_", "_rld_", "_fir", "_div", "_dge", "_dor_"];

	/// <param name="read">Gives the animations of a file, or null if the game hasn't got it.</param>
	public static MoveSet Build( RageGame game, RageAxes axes, RageSkeleton skeleton, Func<string, List<RageClip>> read, string style = null, bool woman = false, bool lead = true, Carry carry = Carry.Nothing, string held = null )
	{
		var legs = new Legs( skeleton, axes );
		var files = Files( game, style, woman, lead, carry ).Where( x => x.File is not null ).Select( x => (Clips: read( x.File ) ?? [], x.Prefix) ).ToArray();
		var missing = new List<string>();
		Finder From( params string[] names ) => new( [.. names.Where( x => x is not null ).Select( x => (read( x ) ?? [], "") )], axes, missing );
		var set = game == RageGame.Rdr2 ? Red( read, skeleton, axes, legs, missing, style, woman, carry ) : game == RageGame.GtaV
			? Five( new Finder( files, axes, missing ), From( style is null ? null : $"{style.Replace( "move_", "move_stealth@" )}@unarmed@core", "move_stealth@generic@core" ), From( style is null ? null : $"{style}_idles@generic", "move_m@generic_idles@std" ),
				carry == Carry.Nothing ? null : From( "move_strafe@generic" ), carry == Carry.Nothing ? null : From( "move_strafe@stealth", "move_stealth@generic@core" ), Burden.Of( held, read ) )
			: game == RageGame.GtaIv
			? Gta( new Finder( files, axes, missing ), From( carry switch { Carry.Long => "move_crouch_rifle", Carry.Heavy => "move_crouch_rpg", Carry.Pistol => "move_crouch_hgun", _ => null }, "move_crouch" ),
				carry == Carry.Nothing ? null : From( "move_combat_strafe" ), carry == Carry.Nothing ? null : From( "move_combat_strafe_c" ), woman )
			: Rdr( new Finder( files, axes, missing ), carry );
		set.Missing.AddRange( missing );
		foreach ( var part in new[] { set, set.Crouched } ) { part?.Measure( legs ); part?.Aim?.Measure( legs ); }
		return set;
	}

	/// <summary>Finds animations by their exact name. Similar ones are often additions to put on top of another, or someone being shot.</summary>
	sealed class Finder( (List<RageClip> Clips, string Prefix)[] files, RageAxes axes, List<string> missing )
	{
		public RageAxes Axes => axes;
		public Stride One( string name, float from = 0, float to = float.MaxValue, bool airborne = false )
		{
			foreach ( var (clips, prefix) in files )
				if ( clips.FirstOrDefault( x => Called( x, prefix + name ) ) is { Duration: > 0 } clip ) return new Stride( clip, axes, from, to ) { Airborne = airborne };
			missing.Add( name );
			return null;
		}
		/// <summary>The first of several that there is.</summary>
		public Stride First( params string[] names )
		{
			foreach ( var name in names )
				if ( One( name ) is { } found ) return found;
			return null;
		}
		public Stride[] Any( params string[] names ) => [.. names.Select( x => One( x ) ).OfType<Stride>()];
		static bool Called( RageClip clip, string name ) => clip.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) || clip.Aliases.Any( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
	}

	static AimMoves GtaAim( Finder on )
	{
		(float, Stride)[] Ways( string pace ) => [.. new[] { (0f, pace), (45, $"{pace}_strafe_l45"), (90, $"{pace}_strafe_l"), (135, $"{pace}_strafe_bl45"), (180, $"{pace}_strafe_b"), (-135, $"{pace}_strafe_br45"), (-90, $"{pace}_strafe_r"), (-45, $"{pace}_strafe_r45") }
			.Select( x => (x.Item1, on?.One( x.Item2 )) ).Where( x => x.Item2 is not null )];
		// It holds a whole turn, and a quarter of one is enough at a time
		return on?.One( "idle" ) is not { } idle ? null : new( idle, Ways( "walk" ), Ways( "run" ), on.One( "turn_360_l", 0, 25 / 30f ), on.One( "turn_360_r", 0, 25 / 30f ) );
	}

	/// <summary>Whether an animation is of having a weapon in their hands while they get about.</summary>
	public static bool Carries( string name ) => name is "idle" or "walk" or "run" or "sprint";

	/// <summary>What somebody's arms do with a weapon while they get about, which in GTA V goes on top of any way of doing that.</summary>
	internal sealed class Burden( RageClip still, RageClip walk, RageClip run, RageClip sprint )
	{
		/// <summary>Both arms, by the numbers of their bones. The game leaves out the back too.</summary>
		internal static readonly HashSet<ushort> Arms = [.. "64729 45509 61163 18905 26610 4089 4090 26611 4169 4170 26612 4185 4186 26613 4137 4138 26614 4153 4154 60309 36029 10706 40269 28252 57005 58866 64016 64017 58867 64096 64097 58868 64112 64113 58869 64064 64065 58870 64080 64081 28422 6286".Split( ' ' ).Select( ushort.Parse )];

		public static Burden Of( string file, Func<string, List<RageClip>> read )
		{
			if ( file is null || read( file ) is not { } clips ) return null;
			RageClip Named( string name ) => clips.FirstOrDefault( x => x.Name == name );
			return Named( "idle" ) is not { } still ? null : new( still, Named( "walk" ) ?? still, Named( "run" ) ?? still, Named( "sprint" ) ?? Named( "run" ) ?? still );
		}

		/// <param name="pace">Standing, walking, running or sprinting.</param>
		public Stride On( Stride stride, int pace, RageAxes axes ) => stride is null ? null
			: new( stride.Clip.With( pace switch { 0 => still, 1 => walk, 2 => run, _ => sprint }, Arms ), axes, stride.From, stride.From + stride.Duration ) { Airborne = stride.Airborne };
	}

	static AimMoves FiveAim( Finder on )
	{
		if ( on?.One( "idle" ) is not { } idle ) return null;
		(float, Stride)[] Ways( string pace ) => [.. new[] { "fwd_0", "fwd_45", "fwd_90", "fwd_-45", "bwd_-90", "bwd_-135", "bwd_180", "bwd_135" }.Select( x => on.One( $"{pace}_{x}_loop" ) ).OfType<Stride>()
			// Which way each goes is measured, as whether that's the way they face or the way they step isn't in the names
			.Select( x => (x.Moved( 0, x.Duration ) is var (a, l) ? MathF.Atan2( l, a ) * 180 / MathF.PI : 0, x) )];
		return new( idle, Ways( "walk" ), Ways( "run" ), on.One( "idle_turn_left_fast" ), on.One( "idle_turn_right_fast" ) );
	}

	static MoveSet Five( Finder on, Finder low, Finder idles, Finder aim, Finder aimLow, Burden burden )
	{
		Stride With( Stride stride, int pace ) => burden is null ? stride : burden.On( stride, pace, on.Axes );
		Stride[] Any( Finder from, int pace, params string[] names ) => [.. from.Any( names ).Select( x => With( x, pace ) )];
		// They leave the ground a third of a second in, and the rest of it is how they fly
		const float off = 0.3f;
		Leap Jump( string foot, string land ) => new( With( on.One( $"jump_launch_{foot}", 0, off ), 0 ), With( on.One( $"jump_launch_{foot}", off, airborne: true ), 0 ), With( on.One( $"{land}_{foot}" ), 1 ), 205 );
		return new()
		{
			Idle = With( on.One( "idle" ), 0 ),
			Gaits = [.. Any( on, 1, "walk" ), .. Any( on, 2, "run" ), .. Any( on, 3, "sprint" )],
			Starts = [Any( on, 1, "wstart_l_0", "wstart_l_-90", "wstart_r_90", "wstart_l_-180", "wstart_r_180" ), Any( on, 2, "rstart_l_0", "rstart_l_-90", "rstart_r_90", "rstart_l_-180", "rstart_r_180" )],
			Stops = [Any( on, 0, "wstop_quick_l_0", "wstop_quick_r_0" ), Any( on, 0, "rstop_quick_l", "rstop_quick_r" ), Any( on, 0, "rstop_l", "rstop_r" )],
			Turns = [Any( on, 1, "walk_turn_180_l", "walk_turn_180_r" ), Any( on, 2, "run_turn_180_l", "run_turn_180_r" ), Any( on, 2, "run_turn_180_l", "run_turn_180_r" )],
			Leaps = [Whole( Jump( "l", "land_stop" ) ), Whole( Jump( "l", "jump_land" ), Jump( "r", "jump_land" ) )],
			Fall = With( on.One( "fall_med", airborne: true ), 0 ),
			HardLanding = With( on.One( "high_land_stand" ), 0 ),
			Roll = on.One( "land_roll" ),
			Fidgets = burden is not null ? [] : idles.Any( "fidget_look_around", "fidget_impatient", "fidget_rub_chin", "fidget_step_around", "fidget_stretch_neck", "idle_a", "idle_b", "idle_c", "idle_d", "idle_e" ),
			Aim = FiveAim( aim ),
			// Nobody crouches here, they sneak
			Crouched = low.One( "idle" ) is not { } sneaking ? null : new()
			{
				Idle = With( sneaking, 0 ),
				Aim = FiveAim( aimLow ),
				Gaits = [.. Any( low, 1, "walk" ), .. Any( low, 2, "run" )]
			}
		};
	}

	// ---- Red Dead Redemption 2, where every pace is a file of its own and only some of the characters have all of them

	/// <summary>Whoever plays the older of its two leads came to a halt straight ahead, and was asked to do that for everybody.</summary>
	const string Halts = "mech_loco_m@character@john_marston";

	/// <param name="style">Where the files with how this one walks begin.</param>
	static MoveSet Red( Func<string, List<RageClip>> read, RageSkeleton skeleton, RageAxes axes, Legs legs, List<string> missing, string style, bool woman, Carry carry )
	{
		string[] ways = [.. new[] { style, woman ? "mech_loco_f@generic" : null, "mech_loco_m@generic" }.Where( x => x is not null ).Distinct()];
		var known = new Dictionary<string, List<RageClip>>();
		// One or two were never finished and only have somebody's legs
		List<RageClip> File( string name ) => known.TryGetValue( name, out var clips ) ? clips : known[name] = [.. (read( name ) ?? []).Where( x => x.Tracks.Count( t => t.Track == TrackId.BoneRotation ) > 40 )];
		// Everything's called the same in each of them, so they're looked through one at a time
		Finder In( IEnumerable<string> files ) => new( [.. files.Distinct().Select( x => (File( x ), "") )], axes, missing );
		Finder On( string stance, string pace, params string[] more ) => In( [.. ways.Select( x => $"{x}@{stance}@unarmed@{pace}" ), .. more] );
		Stride Once( Stride whole ) => whole is null ? null : Pair( whole, skeleton, axes, legs );

		// Walking with something in hand is an animation of all of them for only a few of its paces, and the rest is only what their arms do then
		var what = carry switch { Carry.Pistol => "shortarms|revolver", Carry.Long or Carry.Heavy => "longarms|rifle", _ => null };
		var arms = what is null ? null : Arms( skeleton );
		string Held( string stance, string pace ) => $"mech_weapons_{what.Split( '|' )[0]}@loco@arthur@{stance}@{what.Split( '|' )[1]}@{pace}";
		RageClip Holding( string stance, string pace ) => what is null ? null : File( Held( stance, pace ) ).FirstOrDefault( x => x.Name == (pace == "idle" ? "idle" : "move") );
		Stride With( Stride stride, RageClip over ) => stride is null || over is null ? stride : new( stride.Clip.With( over, arms ), axes, stride.From, stride.From + stride.Duration ) { Airborne = stride.Airborne, Seam = stride.Seam };

		Stride Gait( string stance, string pace )
		{
			if ( Holding( stance, pace ) is { } armed ) return Once( new Stride( armed, axes ) );
			return With( Once( On( stance, pace, $"{Halts}@{stance}@unarmed@{pace}", $"mech_loco_m@character@arthur@{stance}@unarmed@{pace}" ).One( "move" ) ), Holding( stance, "idle" ) );
		}
		Stride Still( string stance )
		{
			if ( Holding( stance, "idle" ) is { } armed ) return new Stride( armed, axes );
			var found = On( stance, "idle", $"mech_loco_m@character@arthur@{stance}@unarmed@idle" ).One( "idle" );
			// Their fingers are in another, which is the same otherwise
			if ( found is null || stance != "normal" || !found.Clip.Tracks.Any( x => x.Bone == 0 ) || File( "mech_loco_m@character@arthur@normal@unarmed@idle_inspection" ).FirstOrDefault( x => x.Name == "idle" ) is not { } hands ) return found;
			return new Stride( found.Clip.With( hands, [.. skeleton.Bones.Where( x => x.Name.Contains( "_Finger", StringComparison.Ordinal ) ).Select( x => x.Id )] ), axes, found.From, found.From + found.Duration );
		}
		// The game has them shift about all the time, and there are others for a gun in one hand or in both
		Stride[] Fidgets()
		{
			const string from = "mech_loco_m@character@arthur@fidgets@";
			string[] shifts = ["weight_shift_a", "weight_shift_b", "weight_shift_c", "weight_shift_d"];
			var small = In( [$"{from}normal@unarmed@_variations@subtle"] );
			var with = carry switch { Carry.Pistol => "pistol", Carry.Long or Carry.Heavy => "rifle", _ => null };
			if ( with is null )
				return carry != Carry.Nothing ? [] : Mixed( [.. small.Any( shifts ), .. small.Any( "look_down", "hip_stretch" )],
					[.. small.Any( "big_exhale", "both_shoulder_roll", "l_neck_roll", "l_shoulder_roll", "r_neck_roll", "r_hand_stretch" ), .. In( [$"{from}normal@unarmed"] ).Any( "neck_adjust_a", "scratch_cheek_left_a", "scratch_neck_left_a", "scratch_nose_right_a", "shoulder_roll_left_a", "wrist_shake_right_a" )] );
			var own = In( [$"{from}normal@{with}@_variations@subtle"] );
			return Mixed( [.. small.Any( shifts ).Select( x => With( x, Holding( "normal", "idle" ) ) )], with == "pistol" ? [.. own.Any( "r_hand_roll", "r_hand_roll_b", "r_hand_roll_c", "r_hand_stretch", "r_hand_stretch_b" ), .. In( [$"{from}glances@pistol"] ).Any( "left", "up_right" )]
				: own.Any( "inhale", "l_shoulder_roll", "r_shoulder_roll", "shoulder_roll", "shoulder_shrug", "shoulder_shrug_b", "l_grip_finger_stretch" ) );
		}
		// One and then the other, as the next is never far from the last
		static Stride[] Mixed( Stride[] one, Stride[] other ) => [.. Enumerable.Range( 0, Math.Max( one.Length, other.Length ) ).SelectMany( i => new[] { one.Length > 0 ? one[i % one.Length] : null, other.ElementAtOrDefault( i ) } ).OfType<Stride>()];
		Stride[] Starts( string pace, Stride gait )
		{
			var on = On( "normal", pace, $"mech_loco_m@character@arthur@normal@unarmed@{pace}" );
			Stride[] found = [.. new[] { "start_fwd_0", "start_left_-135", "start_right_135", "start_back_left_-180", "start_back_right_180", "start_left_-45", "start_right_45" }.Select( x => on.One( x ) ).OfType<Stride>()];
			// They keep on going for seconds once they have, and that's what the rest is for
			return [.. found.Select( x => With( Going( x, gait ), Holding( "normal", "idle" ) ) )];
		}
		Stride[] Stops( string pace, params string[] names )
		{
			var on = In( [.. ways.Select( x => $"{x}@normal@unarmed@{pace}" ).Where( x => !x.Contains( "@arthur@" ) ), $"{Halts}@normal@unarmed@{pace}"] );
			return [.. on.Any( names ).Select( x => With( Halted( x ), Holding( "normal", "idle" ) ) )];
		}

		var idle = Still( "normal" );
		Stride[] gaits = [.. new[] { Gait( "normal", "walk" ), Gait( "normal", "run" ), Gait( "normal", "sprint" ) }.OfType<Stride>()];
		var (walk, run) = (gaits.ElementAtOrDefault( 0 ), gaits.ElementAtOrDefault( 1 ));
		var leaps = In( ["mech_jump@unarmed@base@short"] );
		var still = Holding( "normal", "idle" );
		// They're off the ground this long after they've begun, and there's nothing for coming down but going on
		const float off = 0.19f, up = 195;
		Leap Jump( string how, Stride next ) => new( With( leaps.One( how, 0, off ), still ), With( leaps.One( how, off, 0.95f, airborne: true ), still ), next is null ? null : new Stride( next.Clip, axes, next.From, next.From + Math.Min( 0.3f, next.Duration ) ), up );
		var crouching = Still( "crouch" );
		return new()
		{
			Idle = idle,
			Gaits = gaits,
			Starts = [Starts( "walk", walk ), Starts( "run", run )],
			Stops = [Stops( "walk", "stop_quick_l_0", "stop_quick_r_0" ), Stops( "run", "stop_quick_l", "stop_quick_r" ), Stops( "run", "stop_l", "stop_r" )],
			Turns = [],
			Leaps = [Whole( Jump( "walk_lf", idle ) ), Whole( Jump( "walk_lf", walk ), Jump( "walk_rf", walk ) ), Whole( Jump( "run_lf", run ), Jump( "run_rf", run ) )],
			Fall = With( In( ["mech_fall@unarmed"] ).One( "fall_loop_med", airborne: true ), still ),
			Fidgets = woman ? [] : Fidgets(),
			Restless = 0.3f,
			Aim = carry == Carry.Nothing ? null : RedAim( In, Once, "", carry, idle ),
			Crouched = crouching is null ? null : new()
			{
				Idle = crouching,
				Gaits = [.. new[] { Gait( "crouch", "walk" ), Gait( "crouch", "run" ) }.OfType<Stride>()],
				Aim = carry == Carry.Nothing ? null : RedAim( In, Once, "crouch@", carry, crouching )
			}
		};
	}

	/// <summary>Everything that hangs from either shoulder.</summary>
	static HashSet<ushort> Arms( RageSkeleton skeleton )
	{
		var found = new HashSet<int>();
		for ( var i = 0; i < skeleton.Bones.Length; i++ )
			if ( skeleton.Bones[i].Name is "SKEL_L_Clavicle" or "SKEL_R_Clavicle" || found.Contains( skeleton.Bones[i].Parent ) ) found.Add( i );
		return [.. found.Select( x => skeleton.Bones[x].Id )];
	}

	/// <summary>
	/// Everybody only ever goes at an angle here, and straight on is half to the left and half to the right. There are two for every
	/// corner, as their hips can be turned one way or the other for it, so each counts for its own side of that corner.
	/// </summary>
	static AimMoves RedAim( Func<IEnumerable<string>, Finder> look, Func<Stride, Stride> once, string low, Carry carry, Stride idle )
	{
		var held = carry is Carry.Long or Carry.Heavy ? "2h@rifle" : "1h@pistol";
		var on = look( [$"mech_strafe@cowboy@{low}{held}@moving", $"mech_strafe@cowboy@{held}@moving"] );
		(float, Stride)[] Ways( string pace ) => [.. new[] { ("fwd_-45", 44.9f), ("left_-45", 45.1f), ("left_-135", 134.9f), ("bwd_-135", 135.1f), ("bwd_135", -135.1f), ("right_135", -134.9f), ("right_45", -45.1f), ("fwd_45", -44.9f) }
			.Select( x => (x.Item2, once( on.One( $"{pace}_strafe_{x.Item1}" ) )) ).Where( x => x.Item2 is not null )];
		return idle is null ? null : new( idle, Ways( "walk" ), Ways( "run" ), null, null );
	}

	/// <summary>
	/// One pair of steps out of an animation that goes on for a lot of them. No two are quite alike, so it's the one that ends the
	/// most like it began.
	/// </summary>
	static Stride Pair( Stride whole, RageSkeleton skeleton, RageAxes axes, Legs legs )
	{
		const float rate = 30;
		var clip = whole.Clip;
		var count = (int)(whole.Duration * rate);
		if ( whole.Duration < 0.8f || legs.Both.Length < 2 ) return whole;
		int[] parts = [.. legs.Both.SelectMany( x => new[] { x.Knee, x.Toe } ), .. new[] { "SKEL_L_Hand", "SKEL_R_Hand", "SKEL_L_Forearm", "SKEL_R_Forearm", "SKEL_Head" }.Select( skeleton.IndexOfName ).Where( x => x >= 0 )];
		var places = new RVec3[count + 1][];
		for ( var i = 0; i <= count; i++ ) places[i] = [.. parts.Select( x => legs.Place( x, clip, whole.From + i / rate ) )];
		float Off( int a, int b )
		{
			var sum = 0f;
			for ( var k = 0; k < parts.Length; k++ ) sum += (places[a][k] - places[b][k]).LengthSquared;
			return sum;
		}
		// How long a pair takes, which is how soon they're all back where they were. The next few after that are as good, and hold two or three.
		var shortest = (int)(0.38f * rate);
		var sums = new float[Math.Max( 0, Math.Min( count - 2, (int)(1.6f * rate) ) - shortest + 1 )];
		if ( sums.Length < 3 ) return whole;
		for ( var k = 0; k < sums.Length; k++ )
		{
			var by = shortest + k;
			for ( var i = 0; i + by <= count; i++ ) sums[k] += Off( i, i + by );
			sums[k] /= count - by + 1;
		}
		var usual = sums.Average();
		var length = shortest + (Enumerable.Range( 1, sums.Length - 2 ).Where( k => sums[k] < usual * 0.4f && sums[k] <= sums[k - 1] && sums[k] <= sums[k + 1] ).Select( x => (int?)x ).FirstOrDefault() ?? Array.IndexOf( sums, sums.Min() ));
		var (from, to, best) = (0, length, float.MaxValue);
		for ( var by = length - 2; by <= length + 2; by++ )
			for ( var i = 1; i + by < Math.Max( length + 3, count - 6 ) && i + by < count; i++ )
				// Where they're going has to fit too, not only where they are
				if ( Off( i, i + by ) + Off( i - 1, i + by - 1 ) + Off( i + 1, Math.Min( count, i + by + 1 ) ) is var off && off < best ) (from, to, best) = (i, i + by, off);
		return new Stride( clip, axes, whole.From + from / rate, whole.From + to / rate ) { Seam = Math.Clamp( (count - to) / rate, 0, 0.22f ) };
	}

	/// <summary>A start, up to when it has turned them as far as it does and has them going about as fast as they will.</summary>
	static Stride Going( Stride start, Stride gait )
	{
		var end = start.Duration;
		var full = (gait?.Speed ?? start.Speed) * 0.85f;
		for ( var t = 0.45f; t < start.Duration; t += 1 / 30f )
		{
			var (x, y) = start.Moved( t - 0.1f, t );
			if ( MathF.Abs( start.Turn - start.TurnedBy( t ) ) > 4 || MathF.Sqrt( x * x + y * y ) < full * 0.1f ) continue;
			end = Math.Min( end, t + 0.15f );
			break;
		}
		return new Stride( start.Clip, start.Axes, start.From, start.From + end );
	}

	/// <summary>A halt, without the seconds they go on standing there.</summary>
	static Stride Halted( Stride stop )
	{
		var end = stop.Duration;
		while ( end > 0.5f && stop.Moved( end - 0.1f, end ) is var (x, y) && x * x + y * y < 0.06f ) end -= 1 / 30f;
		return new Stride( stop.Clip, stop.Axes, stop.From, stop.From + Math.Min( stop.Duration, end + 0.45f ) );
	}

	static AimMoves RdrAim( Finder on, string stance, string what )
	{
		// They count from behind, and round to the left
		(float, Stride)[] Ways( string pace ) => [.. new[] { 0, 45, 90, 135, 180, 225, 270, 315 }.Select( x => (Degrees.Wrap( 180 - x ), on.One( $"{stance}_{what}_{x:000}_{pace}" )) ).Where( x => x.Item2 is not null )];
		return (on.One( $"{stance}_{what}_stn_mid_for_fir", 0, 0.034f ) ?? on.One( $"{stance}_{what}_stn" )) is not { } idle ? null : new( idle, Ways( "wlk" ), Ways( "run" ), on.One( $"{stance}_{what}_stn_lft_tur" ), on.One( $"{stance}_{what}_stn_rgt_tur" ) );
	}

	static MoveSet Gta( Finder on, Finder low, Finder aim, Finder aimLow, bool woman )
	{
		static Leap Jump( Finder on, string foot ) => new( on.One( $"jump_takeoff_{foot}" ), on.One( $"jump_inair_{foot}", airborne: true ), on.One( $"jump_land_{foot}" ), 225 );
		// Crouches, is off the ground from here to here, and stands up again
		const float up = 17 / 30f, down = 30.5f / 30f;
		return new()
		{
			Idle = on.One( "idle" ),
			Gaits = on.Any( "walk", "run", "sprint" ),
			Starts = [on.Any( "wstart", "wstart_turn_l90", "wstart_turn_r90", "wstart_turn_l180", "wstart_turn_r180" ), on.Any( "runstart_fwd", "runstart_l_90", "runstart_r_90", "runstart_l_180", "runstart_r_180" )],
			Stops = [on.Any( "wstop_l", "wstop_r" ), on.Any( "rstop_l", "rstop_r" ), on.Any( "sstop_l", "sstop_r" )],
			Turns = [on.Any( "walk_turn_180_l", "walk_turn_180_r" ), on.Any( "run_turn_180_l", "run_turn_180_r" ), on.Any( "sprint_turn_180_l", "sprint_turn_180_r" )],
			Leaps =
			[
				Whole( new Leap( on.One( "jump_on_spot", 0, up ), on.One( "jump_on_spot", up, down, airborne: true ), on.One( "jump_on_spot", down ), 185 ) ),
				Whole( Jump( on, "l" ), Jump( on, "r" ) )
			],
			Fall = on.One( "fall_fall", airborne: true ),
			HardLanding = on.One( "fall_land" ),
			Roll = on.One( "jump_land_roll" ),
			// They were made for Niko, so women only do the ones that suit anybody
			Fidgets = [.. on.Any( "idle_look_l", "idle_look_r", "idle_look_back", "idle_fix_hair" ), .. woman ? [] : on.Any( "idle_crackknuckles", "idle_scratch_head", "idle_shakelegs", "idle_look_at_sky", "idle_long_lookaround" )],
			Aim = GtaAim( aim ),
			Crouched = low.One( "idle" ) is not { } idle ? null : new()
			{
				Idle = idle,
				Aim = GtaAim( aimLow ),
				Gaits = low.Any( "walk", "run" ),
				Starts = [low.Any( "wstart" )],
				Stops = [low.Any( "wstop_l", "wstop_r" ), low.Any( "rstop_l", "rstop_r" )]
			}
		};
	}

	static MoveSet Rdr( Finder on, Carry carry )
	{
		// The same names with something else in their middle. A gun carried low has a letter more.
		var (what, low) = carry switch { Carry.Nothing => ("hnd", ""), Carry.Long => ("rfl", "n"), Carry.Thrown => ("dyn", ""), _ => ("ptl", "") };
		var armed = carry != Carry.Nothing;
		static Leap Jump( Finder on, string how, float up ) => new( on.One( $"nor_hnd_{how}_jmp_lch" ), on.One( $"nor_hnd_{how}_jmp_air", airborne: true ), on.One( $"nor_hnd_{how}_jmp_lnd" ), up );
		Stride[] Named( string stance, string pace, params string[] names )
		{
			Stride[] By( string held, string at ) => on.Any( [.. names.Select( x => string.Format( x, $"{stance}_{held}", at ) )] );
			var found = armed ? By( what, pace + low ) : [];
			if ( armed && found.Length == 0 && low.Length > 0 ) found = By( what, pace );
			return found.Length > 0 ? found : By( "hnd", pace );
		}
		Stride[] Starts( string stance, string pace ) => Named( stance, pace, "{0}_for_{1}_ent", "{0}_lft_{1}_ent", "{0}_rgt_{1}_ent", "{0}_180_{1}_ent" );
		Stride[] Stops( string stance, string pace ) => Named( stance, pace, "{0}_for_{1}_sto_00", "{0}_for_{1}_sto_25", "{0}_for_{1}_sto_50", "{0}_for_{1}_sto_75", "{0}_for_{1}_sto" );
		Stride Gait( string stance, string pace ) => armed ? on.First( $"{stance}_{what}_for_{pace}{low}", $"{stance}_{what}_for_{pace}", $"{stance}_hnd_for_{pace}" ) : on.One( $"{stance}_hnd_for_{pace}" );
		Stride Still( string stance ) => armed ? on.First( $"{stance}_{what}_stn{low}", $"{stance}_{what}_stn", $"{stance}_hnd_stn" ) : on.One( $"{stance}_hnd_stn" );
		return new()
		{
			Idle = Still( "nor" ),
			Gaits = [.. new[] { Gait( "nor", "wlk" ), Gait( "nor", "run" ), Gait( "nor", "spr" ) }.OfType<Stride>()],
			Starts = [Starts( "nor", "wlk" ), Starts( "nor", "run" )],
			Stops = [Stops( "nor", "wlk" ), Stops( "nor", "run" ), [.. Stops( "nor", "spr" ), .. Stops( "nor", "run" )]],
			Turns = [[], on.Any( "nor_hnd_for_run_180_tur" ), on.Any( "nor_hnd_for_run_180_tur" )],
			Aim = armed ? RdrAim( on, "nor", what ) : null,
			Leaps =
			[
				Whole( Jump( on, "stn_upp", 235 ) ),
				Whole( Jump( on, "wlk_flc", 190 ), Jump( on, "wlk_frc", 190 ) ),
				Whole( Jump( on, "run_flc", 240 ), Jump( on, "run_frc", 240 ) )
			],
			Fall = on.One( "nor_hnd_jmp_fal", airborne: true ),
			HardLanding = on.One( "nor_hnd_stn_upp_jmp_lnd" ),
			Fidgets = armed ? [] : on.Any( "nor_hnd_stn_dust_off", "nor_hnd_stn_sweat_wiping", "nor_hnd_stn_look_r", "nor_hnd_stn_look_down_r", "nor_hnd_stn_look_arnd",
				"nor_hnd_stn_stretch", "nor_hnd_stn_look_around", "nor_hnd_stn_bored", "nor_hnd_stn_clean_lt_arm", "nor_hnd_stn_looklt", "nor_hnd_stn_lookrt", "nor_hnd_stn_scratch_neck", "nor_hnd_stn_check_nails", "nor_hnd_stn_wipeface" ),
			Crouched = Still( "crc" ) is not { } idle ? null : new()
			{
				Idle = idle,
				Gaits = [.. new[] { Gait( "crc", "wlk" ), Gait( "crc", "run" ) }.OfType<Stride>()],
				Starts = [Starts( "crc", "wlk" ), Starts( "crc", "run" )],
				Stops = [Stops( "crc", "wlk" ), Stops( "crc", "run" )],
				Aim = armed ? RdrAim( on, "crc", what ) : null
			}
		};
	}

	static Leap[] Whole( params Leap[] leaps ) => [.. leaps.Where( x => x is { Launch: not null, Air: not null, Land: not null } )];

	void Measure( Legs legs )
	{
		if ( Gaits.Length == 0 ) return;
		foreach ( var gait in Gaits.Skip( 1 ) ) gait.Align( Gaits[0], legs );
		Stride Gait( int pace ) => Gaits[Math.Min( pace, Gaits.Length - 1 )];
		foreach ( var by in new[] { Starts, Stops, Turns } )
			for ( var pace = 0; pace < by.Length; pace++ )
				foreach ( var stride in by[pace] ) stride.Match( Gait( pace ), legs );
		for ( var pace = 1; pace < Leaps.Length; pace++ )
			// GTA IV has only the one from a run, and uses it for both
			foreach ( var leap in Leaps[pace] )
			{
				leap.Launch.Match( Gait( Leaps.Length > 2 ? pace - 1 : 1 ), legs );
				leap.Land.Match( Gait( Leaps.Length > 2 ? pace - 1 : 1 ), legs );
			}
		Roll?.Match( Gait( 1 ), legs );
	}
}
