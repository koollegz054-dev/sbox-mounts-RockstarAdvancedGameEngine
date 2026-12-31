using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Animation;

/// <summary>Part of an animation, and what happens in it.</summary>
/// <param name="Parts">What the gun's own moving parts do meanwhile, from its beginning. Null if they don't.</param>
/// <param name="Cues">Timed from where this part begins.</param>
internal sealed record Stroke( RageClip Clip, float From, float To, RageClip Parts, Cue[] Cues )
{
	public float Duration => Math.Max( 0, To - From );
	/// <summary>When the most important thing in it happens: something leaves their hand, a blow lands, or rounds go in.</summary>
	public float Moment { get; init; }
	/// <summary>When the weapon appears in their hand or goes from it.</summary>
	public float Shown { get; init; }

	/// <param name="to">Where in the animation it ends. Its end if there's no telling.</param>
	public static Stroke Of( RageClip clip, float from = 0, float to = float.MaxValue, RageClip parts = null )
	{
		if ( clip is not { Duration: > 0 } ) return null;
		to = Math.Min( to, clip.Duration );
		var cues = clip.Cues().Where( x => x.Time >= from - 0.001f && x.Time < to ).Select( x => x with { Time = x.Time - from } );
		if ( parts is not null ) cues = cues.Concat( parts.Cues() );
		return new( clip, from, to, parts, [.. cues.OrderBy( x => x.Time )] ) { Moment = (to - from) * 0.5f, Shown = (to - from) * 0.4f };
	}

	/// <summary>When one of GTA IV's switches is first on, or null.</summary>
	public static float? When( RageClip clip, int flag, float after = 0 )
	{
		foreach ( var cue in clip?.Cues() ?? [] ) if ( (cue.Flags & flag) != 0 && cue.Time >= after ) return cue.Time;
		return null;
	}
}

/// <summary>Everything somebody does with one weapon, by what it's for instead of by what their game calls it.</summary>
internal sealed class ArmSet
{
	/// <summary>Bringing it up, and how it's held once it is. Raising it can be missing, and is then a matter of moving there.</summary>
	public Stroke Raise { get; private set; }
	public Stroke Hold { get; private set; }
	public Stroke Fire { get; private set; }
	public Stroke Lower { get; private set; }
	/// <summary>The same without taking aim, for the game that has that.</summary>
	public Stroke HipHold { get; private set; }
	public Stroke HipFire { get; private set; }
	public Stroke Dry { get; private set; }
	/// <summary>Reloading: before the first round, for every round or all of them, and after the last.</summary>
	public Stroke Before { get; private set; }
	public Stroke Load { get; private set; }
	public Stroke After { get; private set; }
	/// <summary>Whether <see cref="Load"/> is done again for every round.</summary>
	public bool ByOne { get; private set; }
	public Stroke Draw { get; private set; }
	public Stroke Holster { get; private set; }
	/// <summary>Throwing it as far as it'll go, and only a little way.</summary>
	public Stroke Throw { get; private set; }
	public Stroke Toss { get; private set; }
	/// <summary>Setting light to it first.</summary>
	public Stroke Light { get; private set; }
	/// <summary>Hitting somebody with it, one after the other.</summary>
	public Stroke[] Strikes { get; private set; } = [];
	/// <summary>How their fingers are around it when they aren't doing anything with it.</summary>
	public Stroke Grip { get; private set; }
	/// <summary>The same while crouched. Null if there's no difference.</summary>
	public ArmSet Low { get; private set; }

	/// <summary>The same from a horse: ahead, to their left and to their right. Null if they can't.</summary>
	public ArmSet[] Saddle { get; private set; }

	/// <summary>Whether there's anything they can do with it.</summary>
	public bool Works => Hold is not null || Strikes.Length > 0 || Throw is not null;

	/// <param name="read">Gives the animations of a file whose names pass, or null if there's no such file.</param>
	/// <param name="spec">The weapon, or null for bare hands.</param>
	/// <param name="sets">Gives the files with the animations of one of GTA V's sets, best first.</param>
	public static ArmSet Build( RageGame game, RageAxes axes, RageSkeleton skeleton, WeaponSpec spec, Func<string, Func<string, bool>, List<RageClip>> read, Func<string, List<string>> sets = null )
	{
		var made = new ArmSet();
		// Nobody in Red Dead Redemption has held one of these before, so they do what they'd do with the nearest thing they know
		if ( game == RageGame.Rdr1 && spec is { Game: not RageGame.Rdr1 } )
			spec = spec with
			{
				Parts = null,
				Group = spec.Kind switch
				{
					WeaponKind.Pistol or WeaponKind.Smg => "ptl_sauto", WeaponKind.Shotgun => "rfl_pmp", WeaponKind.Sniper => "rfl_bltstrip", WeaponKind.Rifle or WeaponKind.Launcher => "rfl_sauto",
					WeaponKind.Grenade or WeaponKind.Fire => "dyn", _ => "knf_base"
				}
			};
		// GTA IV's guns have others to fall back on already, but what's swung doesn't
		if ( game == RageGame.GtaIv && spec is { Game: not RageGame.GtaIv, Melee: true } ) spec = spec with { Group = spec.Kind == WeaponKind.Knife ? "melee_knife_core" : "melee_baseball_core" };
		if ( game == RageGame.Rdr2 ) made.Red( spec, read );
		else if ( game == RageGame.GtaV ) made.Five( spec, read, sets );
		else if ( game == RageGame.GtaIv ) made.Gta( spec, read );
		else made.Rdr( spec, read, new Reach( skeleton, axes ) );
		return made;
	}

	static RageClip Named( List<RageClip> clips, string name ) => clips?.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) || x.Aliases.Any( a => a.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) );

	// ---- GTA IV, which marks every moment in its animations

	/// <summary>The files to look in for a gun, best first. Those of the episodes' guns aren't all here, so they're held like the nearest one that is.</summary>
	static IEnumerable<string> GtaFiles( WeaponSpec spec )
	{
		yield return spec.Group;
		yield return spec.Kind switch
		{
			WeaponKind.Smg => "gun@mp5k", WeaponKind.Shotgun => spec.Interval < 0.6f ? "gun@baretta" : "gun@shotgun", WeaponKind.Rifle => "gun@ak47", WeaponKind.Sniper => "gun@rifle",
			WeaponKind.Launcher => spec.Group?.Contains( "rocket" ) == true ? "gun@rocket" : "gun@shotgun", _ => "gun@handgun"
		};
	}

	void Gta( WeaponSpec spec, Func<string, Func<string, bool>, List<RageClip>> read )
	{
		if ( spec is null )
		{
			var fists = (read( "melee_player_unarmed", null ) ?? []).Concat( read( "melee_unarmed_base", null ) ?? [] ).ToList();
			Strikes = [.. new[] { "jab", "cross_r", "hook_l", "uppercut_r", "low_kick_r" }.Select( x => Blow( Named( fists, x ) ) ).OfType<Stroke>()];
			return;
		}
		if ( spec.Melee )
		{
			var clips = read( spec.Group, null ) ?? [];
			Strikes = [.. (spec.Kind == WeaponKind.Knife ? new[] { "med_swipe_start_a", "med_swipe_start_b", "partial_swipe" } : ["hook_r", "hook_l", "p_punch"]).Select( x => Blow( Named( clips, x ) ) ).OfType<Stroke>()];
			var sheath = read( "melee_holsters", null );
			(Draw, Holster) = (Swap( Named( sheath, "unholster" ) ), Swap( Named( sheath, "holster" ) ));
			Grip = Stroke.Of( Named( clips, "idle" ), 0, 0.04f );
			return;
		}
		if ( spec.Thrown )
		{
			var clips = read( "throw_grenade", null ) ?? [];
			Take( Named( clips, "aim_partial_trigger" ) );
			(Throw, Toss) = (Thrown( Named( clips, "grenade_throw_overarm" ) ), Thrown( Named( clips, "grenade_throw_short" ) ));
			(Draw, Holster) = (Swap( Named( clips, "unholster" ) ), Swap( Named( clips, "holster" ) ));
			if ( spec.Kind == WeaponKind.Fire ) Light = Stroke.Of( Named( clips, "light_molotov" ) );
			Grip = Hold is null ? null : Hold with { To = Hold.From + 0.04f };
			if ( Named( clips, "grenade_throw_crouch" ) is { } low ) Low = new ArmSet { Raise = Raise, Hold = Hold, Lower = Lower, Throw = Thrown( low ), Toss = Thrown( low ), Draw = Swap( Named( clips, "unholster_crouch" ) ) ?? Draw, Holster = Swap( Named( clips, "holster_crouch" ) ) ?? Holster, Light = Light, Grip = Grip };
			return;
		}

		var files = GtaFiles( spec ).Where( x => !string.IsNullOrEmpty( x ) ).Distinct().Select( x => read( x, null ) ?? [] ).ToList();
		RageClip Find( string name ) => files.Select( x => Named( x, name ) ).FirstOrDefault( x => x is not null );
		Fill( "" );
		if ( Find( "fire_crouch" ) is not null )
		{
			Low = new ArmSet();
			Low.Fill( "_crouch", Find, this );
		}
		void Fill( string how ) => this.Fill( how, Find, null );
	}

	void Fill( string how, Func<string, RageClip> find, ArmSet standing )
	{
		Take( find( $"fire{how}" ) );
		Dry = Stroke.Of( find( "dbfire" ) );
		if ( find( $"reload{how}" ) is { } reload )
		{
			Load = Stroke.Of( reload );
			Load = Load with { Moment = Stroke.When( reload, CueFlags.LoopStart ) ?? Load.Duration * 0.6f };
		}
		(Draw, Holster) = (Swap( find( $"unholster{how}" ) ) ?? standing?.Draw, Swap( find( $"holster{how}" ) ) ?? standing?.Holster);
		if ( Blow( find( $"melee{how}" ) ) is { } blow ) Strikes = [blow];
		(Raise, Hold, Fire, Load) = (Raise ?? standing?.Raise, Hold ?? standing?.Hold, Fire ?? standing?.Fire, Load ?? standing?.Load);
		Grip = Hold is null ? null : Hold with { To = Hold.From + 0.04f };
	}

	/// <summary>
	/// One animation brings it up, holds it there for a while, fires it again and again and puts it down. The switches in it
	/// say where each of those ends.
	/// </summary>
	void Take( RageClip clip )
	{
		if ( clip is null ) return;
		var ready = Stroke.When( clip, CueFlags.Aimed ) ?? Math.Min( 0.2f, clip.Duration / 4 );
		var loop = Stroke.When( clip, CueFlags.LoopStart, ready ) ?? clip.Duration * 0.8f;
		var shot = Stroke.When( clip, CueFlags.Shot, ready ) ?? loop;
		var end = Stroke.When( clip, CueFlags.LoopEnd, shot ) ?? Math.Min( shot + 0.1f, clip.Duration );
		var last = end;
		while ( Stroke.When( clip, CueFlags.LoopEnd, last + 0.01f ) is { } later ) last = later;
		Raise = Stroke.Of( clip, 0, ready );
		Hold = Stroke.Of( clip, ready, Math.Max( ready + 0.04f, loop - 0.05f ) );
		if ( Stroke.When( clip, CueFlags.Shot ) is not null ) Fire = Stroke.Of( clip, shot, Math.Max( end, shot + 0.05f ) );
		if ( clip.Duration - last > 0.1f ) Lower = Stroke.Of( clip, last );
	}

	static Stroke Blow( RageClip clip ) => Stroke.Of( clip ) is not { } made ? null : made with { Moment = Stroke.When( clip, CueFlags.Hit ) ?? made.Duration * 0.4f };
	static Stroke Thrown( RageClip clip ) => Stroke.Of( clip ) is not { } made ? null : made with { Moment = clip.Cues().Where( x => (x.Flags & CueFlags.Thrown) == CueFlags.Thrown ).Select( x => (float?)x.Time ).FirstOrDefault() ?? made.Duration * 0.5f };
	static Stroke Swap( RageClip clip ) => Stroke.Of( clip ) is not { } made ? null : made with { Shown = Stroke.When( clip, CueFlags.Shown | CueFlags.Hidden ) ?? made.Duration * 0.4f };

	// ---- GTA V, which has an animation for everything, and marks what happens in each

	/// <summary>The set of the best known gun of a kind, for the other games' and any that doesn't say.</summary>
	static string Usual( WeaponSpec spec ) => spec.Kind switch
	{
		WeaponKind.Pistol => "weapons@pistol@pistol", WeaponKind.Smg => "weapons@rifle@lo@smg", WeaponKind.Shotgun => spec.Interval < 0.6f ? "weapons@rifle@lo@shotgun_assault" : "weapons@rifle@lo@pump",
		WeaponKind.Sniper => "weapons@rifle@hi@sniper_rifle", WeaponKind.Launcher => spec.Speed > 40 ? "weapons@heavy@rpg" : "weapons@heavy@grenade_launcher", WeaponKind.Rifle when spec.Endless => "weapons@heavy@minigun",
		WeaponKind.Rifle => "weapons@rifle@lo@carbine", WeaponKind.Knife or WeaponKind.Club => null, _ => "weapons@projectile@"
	};

	/// <summary>The file with how they walk about with a weapon, or null if there's none.</summary>
	/// <param name="files">Gives the files with a set's animations, best first.</param>
	internal static string Carried( WeaponSpec spec, Func<string, List<string>> files, Func<string, List<RageClip>> read ) =>
		(spec.Game == RageGame.GtaV ? new[] { spec.Carrying, spec.Group, Usual( spec ) } : [Usual( spec )]).SelectMany( files ).Distinct().FirstOrDefault( x => read( x )?.Any( c => c.Name == "idle" ) == true );

	void Five( WeaponSpec spec, Func<string, Func<string, bool>, List<RageClip>> read, Func<string, List<string>> sets )
	{
		if ( spec is null )
		{
			var fists = read( "melee@unarmed@streamed_core", x => x is "short_0_punch" or "heavy_punch_a" or "heavy_punch_b" or "heavy_punch_c" ) ?? [];
			Strikes = [.. new[] { "short_0_punch", "heavy_punch_a", "heavy_punch_c", "heavy_punch_b" }.Select( x => Quick( Named( fists, x ) ) ).OfType<Stroke>()];
			return;
		}
		static bool Useful( string x ) => x is "idle_2_aim_fwd_med" or "aim_med_loop" or "aim_med_static" or "fire_med" or "reload_aim" or "w_reload_aim" or "w_fire" or "grip_idle" or "grip" or "idle" or "aim_m" or "throw_m_fb_stand" or "drop_underhand" or "holster" or "unholster" or "unholster_2h"
			or "knife_short_range_0" or "knife_long_range_0" or "short_0_attack" or "long_0_attack" or "pistol_aim_whip" or "rifle_aim_whip" or "holster_2_aim";
		if ( spec.Melee )
		{
			var small = spec.Type?.Contains( "HAMMER" ) == true || spec.Type?.Contains( "CROWBAR" ) == true || spec.Type?.Contains( "NIGHTSTICK" ) == true;
			var clips = (read( spec.Kind == WeaponKind.Knife ? "melee@knife@streamed_core" : small ? "melee@small_wpn@streamed_core" : "melee@large_wpn@streamed_core", Useful ) ?? []).ToList();
			clips.AddRange( read( "melee@large_wpn@streamed_core", Useful ) ?? [] );
			Strikes = [.. (spec.Kind == WeaponKind.Knife ? new[] { "knife_short_range_0", "knife_long_range_0" } : ["short_0_attack", "long_0_attack"]).Select( x => Quick( Named( clips, x ) ) ).OfType<Stroke>()];
			var sheath = read( "melee@holster", Useful );
			(Draw, Holster) = (Swap( Named( sheath, small || spec.Kind == WeaponKind.Knife ? "unholster" : "unholster_2h" ) ), Swap( Named( sheath, "holster" ) ));
			Grip = Stroke.Of( Named( read( small || spec.Kind == WeaponKind.Knife ? "weapons@melee_1h" : "weapons@melee_2h", Useful ), "grip_idle" ), 0, 0.04f );
			return;
		}
		if ( spec.Thrown )
		{
			var clips = (spec.Kind == WeaponKind.Fire ? read( "weapons@projectile@molotov", Useful ) ?? [] : []).Concat( read( "weapons@projectile@", Useful ) ?? [] ).ToList();
			Hold = Stroke.Of( Named( clips, "aim_m" ) );
			(Throw, Toss) = (Quick( Thrown( Named( clips, "throw_m_fb_stand" ) ) ), Quick( Thrown( Named( clips, "drop_underhand" ) ) ));
			Toss ??= Throw;
			var pocket = read( "weapons@holster_1h", Useful );
			(Draw, Holster) = (Swap( Named( pocket, "unholster" ) ), Swap( Named( pocket, "holster" ) ));
			Grip = Stroke.Of( Named( clips, "grip_idle" ), 0, 0.04f );
			return;
		}

		// How it's reloaded is in a set of its own, which also has them leaning over to walk sideways. That's not for anything else.
		var own = spec.Game == RageGame.GtaV;
		List<List<RageClip>> In( params string[] of ) => [.. of.SelectMany( sets ).Distinct().Select( x => read( x, Useful ) ?? [] )];
		var usual = Usual( spec );
		var (files, loading) = (In( own ? spec.Group : null, usual ), In( own ? spec.Loading is { Length: > 0 } loads ? loads : $"{spec.Group}_str" : null, $"{usual}_str" ));
		static RageClip Look( List<List<RageClip>> files, string name ) => files.Select( x => Named( x, name ) ).FirstOrDefault( x => x is not null );
		RageClip Find( string name ) => Look( files, name );
		Raise = Stroke.Of( Find( "idle_2_aim_fwd_med" ) );
		Hold = Stroke.Of( Find( "aim_med_loop" ) ?? Find( "aim_med_static" ) );
		if ( Find( "fire_med" ) is { } fire )
		{
			// It goes on firing for a while, and this only wants one
			var again = Stroke.When( fire, CueFlags.Shot, 0.04f );
			Fire = Stroke.Of( fire, 0, again ?? float.MaxValue, Find( "w_fire" ) );
		}
		if ( (Look( loading, "reload_aim" ) ?? Find( "reload_aim" )) is { } reload )
		{
			Load = Stroke.Of( reload, parts: Look( loading, "w_reload_aim" ) ?? Find( "w_reload_aim" ) );
			Load = Load with { Moment = Stroke.When( reload, CueFlags.LoopStart ) ?? Load.Duration * 0.6f };
		}
		(Draw, Holster) = (Swap( Find( "unholster" ) ), Swap( Find( "holster" ) ));
		if ( Quick( Named( read( spec.Carry == Carry.Pistol ? "melee@pistol@streamed_core" : "melee@rifle@streamed_core", Useful ), spec.Carry == Carry.Pistol ? "pistol_aim_whip" : "rifle_aim_whip" ) ) is { } whip ) Strikes = [whip];
		Grip = Stroke.Of( Find( "grip_idle" ) ?? Find( "grip" ) ?? Find( "idle" ), 0, 0.04f );
	}

	/// <summary>A blow, or a throw, without the long while they take to stand easy again after it.</summary>
	static Stroke Quick( RageClip clip ) => Quick( Blow( clip ) );
	static Stroke Quick( Stroke made ) => made is null ? null : made with { To = Math.Min( made.To, made.From + made.Moment + 0.55f ) };

	// ---- Red Dead Redemption 2. Most of its guns only say where somebody's hands have to be, and the game works out the rest.
	// The few that have all of somebody written down stand in for the ones like them.

	/// <summary>The gun that's most like another, among those with everything written down.</summary>
	static string[] RedLike( WeaponSpec spec )
	{
		const string pistol = "mech_weapons_shortarms@base@weapon@", rifle = "mech_weapons_longarms@base@weapon@";
		var own = spec.Game == RageGame.Rdr2 ? spec.Group : null;
		bool Is( string name ) => own?.EndsWith( name, StringComparison.Ordinal ) == true;
		return spec.Carry == Carry.Pistol
			? [own ?? pistol + "semiauto", Is( "@doubleaction" ) || Is( "@schofield" ) ? pistol + "cattleman" : pistol + "semiauto", pistol + "cattleman"]
			: [own ?? rifle + (spec.Kind == WeaponKind.Shotgun ? "pump_action" : "carbine"), Is( "@repeating" ) || Is( "@semiauto" ) ? rifle + "pump_action" : Is( "@carcano" ) ? rifle + "boltaction" : rifle + "winchester", rifle + "carbine"];
	}

	void Red( WeaponSpec spec, Func<string, Func<string, bool>, List<RageClip>> read )
	{
		const string pockets = "mech_inventory@equip@fallback@base@unarmed@", blows = "mech_melee@{0}@_male@_ambient@_healthy@";
		static bool Any( string x ) => true;
		static bool Blows( string x ) => x is "att_sucker_punch_dist_near_v1" or "att_high_hook_dist_near_v1" or "att_high_hook_dist_near_v2" or "att_low_kick_dist_near_v1"
			or "att_combo_hook_pt1_rightside_dist_near_v1_att" or "att_combo_hook_pt1_leftside_dist_near_v1_att" or "att_combo_haymaker_pt1_rightside_dist_near_v1_att";
		(Stroke, Stroke) Pocket( string where ) => read( pockets + where, Any ) is { } clips ? (Swap( Named( clips, "unholster" ) ), Swap( Named( clips, "holster" ) )) : (null, null);
		if ( spec is null )
		{
			var fists = read( string.Format( blows, "unarmed" ) + "_noncombat", Blows );
			Strikes = [.. new[] { "att_sucker_punch_dist_near_v1", "att_high_hook_dist_near_v1", "att_high_hook_dist_near_v2", "att_low_kick_dist_near_v1" }.Select( x => Quick( Named( fists, x ) ) ).OfType<Stroke>()];
			return;
		}
		if ( spec.Melee )
		{
			var clips = read( string.Format( blows, "blade" ) + "_streamed", Blows );
			Strikes = [.. new[] { "att_combo_hook_pt1_rightside_dist_near_v1_att", "att_combo_hook_pt1_leftside_dist_near_v1_att", "att_combo_haymaker_pt1_rightside_dist_near_v1_att" }.Select( x => Quick( Named( clips, x ) ) ).OfType<Stroke>()];
			(Draw, Holster) = Pocket( "belt_melee@blade" );
			Grip = Strikes.FirstOrDefault() is { } first ? first with { To = first.From + 0.04f, Cues = [] } : null;
			return;
		}
		if ( spec.Thrown )
		{
			var (ready, what) = spec.Kind == WeaponKind.Blade ? ("high", spec.Game == RageGame.Rdr2 && spec.Group == "tomahawk" ? "tomahawk" : "knife") : ("low", "dynamite");
			var from = $"mech_weapons_thrown@ready_{ready}@base@weapon@{what}";
			static bool Throws( string x ) => x is "release_m_fb_forward" or "aim_med_0" or "grip" or "ignite" or "aim_m";
			Throw = Thrown( Named( read( $"{from}@throw", Throws ), "release_m_fb_forward" ) );
			Toss = Thrown( Named( read( $"{from}@toss", Throws ), "release_m_fb_forward" ) ) ?? Throw;
			Hold = Stroke.Of( Named( read( $"mech_weapons_thrown@ready_{ready}@base@weapon@{(ready == "high" ? "knife" : what)}@sweep", Throws ), "aim_med_0" ) ?? Named( read( "mech_weapons_thrown@base", Throws ), "aim_m" ) );
			if ( Hold is null && Throw is not null ) Hold = Throw with { To = Throw.From + 0.04f, Cues = [] };
			if ( ready == "low" ) Light = Stroke.Of( Named( read( from, Throws ), "ignite" ) );
			(Draw, Holster) = Pocket( spec.Kind switch { WeaponKind.Blade => what == "knife" ? "throwing_knife" : "tomahawk", WeaponKind.Fire => "satchel@firebottle", _ => "satchel@dynamite" } );
			Grip = Hold is null ? null : Hold with { To = Hold.From + 0.04f };
			return;
		}

		static bool Useful( string x ) => x is "idle_2_aim_fwd_med" or "aim_med_loop" or "aim_med_static" or "fire_med" or "w_fire" or "recoil" or "w_recoil" or "aim_med_0" or "reload_aim" or "w_reload_aim"
			or "reload_start" or "reload_loop" or "reload_end" or "w_reload_start" or "w_reload_loop" or "w_reload_end";
		var likes = RedLike( spec ).Distinct().ToArray();
		List<List<RageClip>> Files( string end ) => [.. likes.Select( x => read( x + end, Useful ) ?? [] )];
		var (files, loading) = (Files( "" ), Files( "_str" ));
		static RageClip Look( List<List<RageClip>> files, string name ) => files.Select( x => Named( x, name ) ).FirstOrDefault( x => x is not null );
		var pistol = spec.Carry == Carry.Pistol;
		Raise = Stroke.Of( Look( files, "idle_2_aim_fwd_med" ) );
		Hold = Stroke.Of( Look( files, "aim_med_loop" ) ?? Named( read( $"mech_weapons_{(pistol ? "short" : "long")}arms@base@sweep", Useful ), "aim_med_0" ) );
		var parts = Named( files[0], "w_fire" ) ?? Named( files[0], "w_recoil" );
		// Working a lever or a bolt takes all of them, and so it's only there for a few. For the others it's the kick alone.
		var works = !pistol && !(spec.Group is null || spec.Group.EndsWith( "springfield" ) || spec.Group.EndsWith( "rollingblock" ) || spec.Group.EndsWith( "doublebarrel" ) || spec.Group.EndsWith( "@semiauto" ));
		// Other games' guns have no lever, and some fire ten times a second
		var strange = !pistol && spec.Game != RageGame.Rdr2;
		var kick = strange ? null : Named( files[0], "fire_med" ) ?? (works ? Look( files, "fire_med" ) : null);
		if ( kick is not null ) Fire = Stroke.Of( kick, parts: parts );
		else if ( ((strange ? Named( read( "mech_weapons_longarms@base@weapon@springfield", Useful ), "recoil" ) : null) ?? Look( files, "recoil" )) is { } recoil && Hold is not null ) Fire = Stroke.Of( Over( recoil, Hold.Clip ), 0, 0.45f, parts );
		if ( Look( loading, "reload_aim" ) is { } reload && !(likes[0].EndsWith( "pump_action" ) || likes[0].EndsWith( "repeating" ) || likes[0].EndsWith( "longarms@base@weapon@semiauto" ) || likes[0].EndsWith( "doublebarrel" )) )
		{
			var own = loading.FindIndex( x => Named( x, "reload_aim" ) is not null );
			Load = Stroke.Of( reload, parts: own == 0 ? Named( loading[0], "w_reload_aim" ) : null );
			Load = Load with { Moment = Stroke.When( reload, CueFlags.LoopStart ) ?? Load.Duration * 0.6f };
		}
		else
		{
			Stroke One( string name ) => Stroke.Of( Look( loading, name ), parts: Named( loading[0], name ) is null ? null : Named( loading[0], $"w_{name}" ) );
			(Before, Load, After) = (One( "reload_start" ), One( "reload_loop" ), One( "reload_end" ));
			ByOne = Load is not null;
		}
		(Draw, Holster) = Pocket( pistol ? "rhip" : "back@longarms" );
		if ( Quick( Named( read( string.Format( blows, "unarmed" ) + "_noncombat", Blows ), "att_high_hook_dist_near_v1" ) ) is { } blow ) Strikes = [blow];
		Grip = Hold is null ? null : Hold with { To = Hold.From + 0.04f, Cues = [] };
	}

	/// <summary>An animation that only moves some of them, with the rest as another has it.</summary>
	static RageClip Over( RageClip some, RageClip rest )
	{
		var length = Math.Min( some.Duration, Math.Max( 0.1f, rest.Duration ) );
		var made = rest.Named( some.Name, some.Hash, 0, length ).With( some.Named( some.Name, some.Hash, 0, length ), [.. some.Tracks.Where( x => x.Track == TrackId.BoneRotation ).Select( x => x.Bone )] );
		return made.Saying( some.Cues() );
	}

	// ---- RDR1, where every moment is an animation of its own

	void Rdr( WeaponSpec spec, Func<string, Func<string, bool>, List<RageClip>> read, Reach reach )
	{
		if ( spec is null )
		{
			var own = read( "gent", x => x.StartsWith( "gent_mel_hnd_stn_ht", StringComparison.Ordinal ) );
			Strikes = [.. new[] { "gent_mel_hnd_stn_hta", "gent_mel_hnd_stn_htb" }.Select( x => reach.Blow( Named( own, x ) ) ).OfType<Stroke>()];
			return;
		}
		if ( spec.Melee )
		{
			var clips = (read( "knf_crc", x => x.Contains( "_hta" ) ) ?? []).Concat( read( "knf_base", x => x.Contains( "_stn_" ) && x.StartsWith( "gent_mel", StringComparison.Ordinal ) ) ?? [] ).ToList();
			Strikes = [.. new[] { "gent_mel_knf_stn_hta", "gent_mel_knf_stn_hta_2", "gent_mel_knf_stn_hta_3" }.Select( x => reach.Blow( Named( clips, x ) ) ).OfType<Stroke>()];
			(Draw, Holster) = (Stroke.Of( Named( clips, "gent_mel_knf_crc_stn_drw" ) ), Stroke.Of( Named( clips, "gent_mel_knf_crc_stn_hls" ) ));
			Grip = Stroke.Of( Named( clips, "gent_mel_knf_stn_rdy" ), 0, 0.04f );
			return;
		}
		if ( spec.Thrown )
		{
			var what = spec.Group.Split( '_' )[0];
			var clips = (read( spec.Group, x => x.Contains( "_stn" ) && !x.Contains( "subtract" ) ) ?? []).Concat( read( $"{what}_base", x => x.Contains( "_stn" ) && !x.Contains( "subtract" ) ) ?? [] ).ToList();
			RageClip One( params string[] names ) => names.Select( x => Named( clips, $"gent_{x}" ) ).FirstOrDefault( x => x is not null );
			Throw = reach.Thrown( One( $"nor_{what}_stn_for_mid_trw", $"nor_{what}_stn_for_aup_mid_trw", "nor_tkn_stn_for_aup_mid_trw" ) );
			Toss = reach.Thrown( One( $"nor_{what}_stn_for_mid_und_trw" ) ) ?? Throw;
			Light = spec.Kind is WeaponKind.Blade ? null : Stroke.Of( One( $"nor_{what}_stn_lgt" ) );
			Hold = Stroke.Of( One( $"nor_{what}_stn_aup" ) ) ?? (Throw is null ? null : Throw with { To = Throw.From + 0.04f });
			(Draw, Holster) = (Stroke.Of( One( $"nor_{what}_stn_drw" ) ), Stroke.Of( One( $"nor_{what}_stn_hls" ) ));
			Grip = Stroke.Of( One( $"nor_{what}_stn", "nor_tkn_stn" ), 0, 0.04f );
			return;
		}

		var pistol = spec.Carry == Carry.Pistol;
		var kind = pistol ? "ptl" : "rfl";
		// A sawed-off shotgun is held in one hand, like a pistol
		var held = spec.Group == "rfl_saw" ? "ptl" : kind;
		static bool Useful( string x ) => (x.EndsWith( "_rld_pre" ) || x.EndsWith( "_rld_mid" ) || x.EndsWith( "_rld_pst" ) || x.Contains( "_fir" ) || x.EndsWith( "_stn_drw" ) || x.EndsWith( "_stn_hls" ) || x.EndsWith( "_stn_hls_pre" ))
			&& x.StartsWith( "gent_", StringComparison.Ordinal ) && !x.Contains( "_run_" ) && !x.Contains( "_wlk_" ) && !x.Contains( "_hog_" ) && !x.Contains( "_col_" ) && !x.Contains( "_coh_" );
		List<List<RageClip>> Files( string end ) => [.. new[] { $"{spec.Group}{end}", $"{held}_base", held, $"{kind}_base", kind }.Distinct().Select( x => read( x, Useful ) ?? [] )];
		var normal = Files( "" );
		var parts = string.IsNullOrEmpty( spec.Parts ) ? null : read( spec.Parts, null );
		RageClip Part( string end ) => parts?.FirstOrDefault( x => x.Name.EndsWith( end, StringComparison.Ordinal ) );

		// The name of the gun is somewhere in the middle, and it isn't always the same as the file's
		static RageClip Like( List<List<RageClip>> files, string stance, string end ) => files.SelectMany( x => x.Where( c => c.Name.Contains( stance ) && c.Name.Contains( end ) ).OrderBy( c => !c.Name.EndsWith( end, StringComparison.Ordinal ) ).ThenBy( c => c.Name.Length ) ).FirstOrDefault();
		Take( normal, "_nor_", null, Like, Part, spec );
		Draw = Stroke.Of( Like( normal, "_nor_", "_stn_drw" ) ?? Like( Files( "_base" ), "_nor_", "_stn_drw" ) );
		Holster = Stroke.Of( Like( normal, "_nor_", $"{kind}_stn_hls" ) ?? Like( normal, "_nor_", "_stn_hls" ) ?? Like( Files( "_base" ), "_nor_", "_stn_hls" ) );
		Low = new ArmSet { Draw = Draw, Holster = Holster };
		var low = Files( "_crc" );
		low.AddRange( normal );
		Low.Take( low, "_crc_", this, Like, Part, spec );
		Low.Draw = Stroke.Of( Like( low, "_crc_", "_stn_drw" ) ) ?? Draw;
		Low.Holster = Stroke.Of( Like( low, "_crc_", "_stn_hls" ) ) ?? Holster;

		var riding = Files( "_hrs" ).Concat( normal ).ToList();
		// The plain rifle has some that point the wrong way, which the lever-action ones don't
		if ( !pistol ) riding.Add( read( "rfl_lvrside_hrs", Useful ) ?? [] );
		var ahead = new ArmSet();
		ahead.Mount( riding, "for", 0, this, Part, reach, !pistol );
		Saddle = [ahead, new ArmSet(), new ArmSet()];
		Saddle[1].Mount( riding, "lft", 90, ahead, Part, reach, !pistol );
		Saddle[2].Mount( riding, "rgt", -90, ahead, Part, reach, !pistol );
	}

	void Take( List<List<RageClip>> files, string stance, ArmSet standing, Func<List<List<RageClip>>, string, string, RageClip> like, Func<string, RageClip> part, WeaponSpec spec )
	{
		var fire = like( files, stance, "_stn_mid_for_fir" ) ?? like( files, stance, "_stn_mid_fir" );
		var hip = like( files, stance, "_stn_hld_mid_fir" );
		(Fire, Hold) = (Stroke.Of( fire, parts: part( "_fir" ) ) ?? standing?.Fire, Still( fire ) ?? standing?.Hold);
		(HipFire, HipHold) = (Stroke.Of( hip, parts: part( "_fir" ) ) ?? standing?.HipFire, Still( hip ) ?? standing?.HipHold);
		RageClip Loading( string end ) => like( files, stance, $"_stn{end}" ) ?? like( files, stance, end );
		(Before, Load, After) = (Stroke.Of( Loading( "_rld_pre" ), parts: part( "_rld_pre" ) ) ?? standing?.Before, Stroke.Of( Loading( "_rld_mid" ), parts: part( "_rld_mid" ) ) ?? standing?.Load, Stroke.Of( Loading( "_rld_pst" ), parts: part( "_rld_pst" ) ) ?? standing?.After);
		// Guns with a magazine have nothing to do for each round, and some take several at once
		ByOne = Load is not null && spec.Game == RageGame.Rdr1 && !(spec.Group is "ptl_sauto" or "ptl_hip" or "ptl_maus" or "rfl_brk" or "rfl_saw" or "rfl_bltstrip" or "ptl_tbrk");
		Grip = Hold;
	}

	/// <summary>What they do from a horse, to one side of it.</summary>
	/// <param name="towards">Which way that is, in degrees to the left.</param>
	/// <param name="other">What to do instead where the game has nothing for that side.</param>
	/// <param name="both">Whether both hands are on the gun, which tells where it points.</param>
	void Mount( List<List<RageClip>> files, string side, float towards, ArmSet other, Func<string, RageClip> part, Reach reach, bool both )
	{
		bool Points( RageClip clip ) => !both || MathF.Abs( Degrees.Wrap( reach.Way( clip, towards < 0 ) - towards ) ) < 60;
		RageClip One( Func<string, bool> fits, bool aims = false ) => files.SelectMany( x => x.Where( c => c.Name.StartsWith( "gent_hrs_", StringComparison.Ordinal ) && fits( c.Name ) && (!aims || Points( c )) ).OrderBy( c => c.Name.Length ) ).FirstOrDefault();
		var (fire, hip) = (One( x => x.Contains( $"_mid_{side}_fir" ) && !x.Contains( "_hld_" ), true ), One( x => x.Contains( $"_hld_mid_{side}_fir" ), true ));
		(Fire, Hold) = (Stroke.Of( fire, parts: part( "_fir" ) ) ?? other.Fire, Still( fire ) ?? other.Hold);
		(HipFire, HipHold) = (Stroke.Of( hip, parts: part( "_fir" ) ) ?? other.HipFire, Still( hip ) ?? other.HipHold);
		Stroke Loading( string end ) => Stroke.Of( One( x => x.Contains( $"_{side}_" ) && x.EndsWith( end, StringComparison.Ordinal ) ), parts: part( end ) );
		(Before, Load, After) = (Loading( "_rld_pre" ), Loading( "_rld_mid" ), Loading( "_rld_pst" ));
		// All of it or none of it, as each part of it starts where the last one ends
		if ( Load is null ) (Before, Load, After) = (other.Before, other.Load, other.After);
		(ByOne, Grip) = (other.ByOne, Hold);
		(Draw, Holster) = (Stroke.Of( One( x => x.EndsWith( "_stn_drw", StringComparison.Ordinal ) ) ) ?? other.Draw, Stroke.Of( One( x => x.EndsWith( "_stn_hls", StringComparison.Ordinal ) ) ) ?? other.Holster);
	}

	/// <summary>How an animation begins, held. The kick starts right after that.</summary>
	static Stroke Still( RageClip clip ) => Stroke.Of( clip ) is not { } made ? null : made with { To = made.From, Cues = [], Parts = null };

	/// <summary>Works out when a hand lets go or lands, for the game that doesn't say.</summary>
	sealed class Reach( RageSkeleton skeleton, RageAxes axes )
	{
		readonly Legs body = new( skeleton, axes );
		readonly int hand = skeleton.IndexOfName( "wrist_r" ), other = skeleton.IndexOfName( "wrist_l" ), chest = skeleton.IndexOfName( "spine03" );

		/// <summary>Which way a rifle points as an animation begins, in degrees to the left.</summary>
		/// <param name="outstretched">Whether it's at the end of their arm, as they can't reach round to that side with both hands on it.</param>
		public float Way( RageClip clip, bool outstretched )
		{
			if ( hand < 0 || other < 0 || chest < 0 ) return 0;
			var (back, front) = outstretched ? (body.Place( chest, clip, 0 ), body.Place( hand, clip, 0 )) : (body.Place( hand, clip, 0 ), body.Place( other, clip, 0 ));
			return MathF.Atan2( front.Y - back.Y, front.X - back.X ) * 180 / MathF.PI;
		}

		/// <summary>A blow lands when the hand is furthest out.</summary>
		public Stroke Blow( RageClip clip )
		{
			if ( Stroke.Of( clip ) is not { } made || hand < 0 ) return Stroke.Of( clip );
			var (best, furthest) = (made.Duration * 0.4f, float.MinValue);
			for ( var t = made.Duration * 0.1f; t < made.Duration * 0.85f; t += 1 / 30f )
				foreach ( var each in new[] { hand, other } )
					if ( each >= 0 && body.Place( each, clip, t ).X is var x && x > furthest ) (best, furthest) = (t, x);
			return made with { Moment = best };
		}

		/// <summary>Something thrown leaves the hand when that's going its fastest.</summary>
		public Stroke Thrown( RageClip clip )
		{
			if ( Stroke.Of( clip ) is not { } made || hand < 0 ) return Stroke.Of( clip );
			var (best, fastest) = (made.Duration * 0.5f, float.MinValue);
			var last = body.Place( hand, clip, 0 );
			for ( var t = 1 / 30f; t < made.Duration * 0.95f; t += 1 / 30f )
			{
				var now = body.Place( hand, clip, t );
				if ( now.X - last.X > fastest ) (best, fastest) = (t, now.X - last.X);
				last = now;
			}
			return made with { Moment = best };
		}
	}
}
