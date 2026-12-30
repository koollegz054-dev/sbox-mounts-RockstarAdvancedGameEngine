using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Weapons;

namespace RageMounts.Core.Animation;

/// <summary>The kinds of cover both games have animations for.</summary>
/// <param name="High">Whether it's tall enough to stand behind. Behind anything lower they crouch.</param>
/// <param name="Left">Whether they look to the left along it, as seen by someone facing it.</param>
/// <param name="Edge">Whether it ends right there, so there's something to look round.</param>
internal readonly record struct CoverKind( bool High, bool Left, bool Edge );

/// <summary>
/// What somebody does behind cover, from their game's own animations. In all of them they face along the wall towards its
/// edge, with the wall to their right on the left side of it and to their left on the right side.
/// </summary>
internal sealed class CoverSet
{
	/// <summary>What they do in one kind of cover.</summary>
	/// <param name="Rest">Waiting. It repeats, unless <paramref name="Still"/> says to keep its first moment.</param>
	/// <param name="Look">Having a look round it now and then.</param>
	/// <param name="Blind">Firing round or over it without looking.</param>
	/// <param name="BlindAt">How far into that their gun is where it should be, from 0 to 1.</param>
	public sealed record Moves( RageClip Rest, bool Still, RageClip Look, RageClip Blind, float BlindAt );

	readonly Dictionary<CoverKind, Moves> moves = [];

	/// <summary>Whether there's anything to show at all.</summary>
	public bool Works => moves.Count > 0;
	public Moves this[CoverKind kind] => moves.GetValueOrDefault( kind ) ?? moves.GetValueOrDefault( kind with { Edge = !kind.Edge } );

	/// <summary>The words each game's names have for what's in their hands.</summary>
	static (string Hold, string Blind) Hands( RageGame game, WeaponSpec spec )
	{
		if ( game == RageGame.GtaV ) return spec is null || !spec.Gun && spec.Kind != WeaponKind.Launcher ? ("core", null) : spec.Kind == WeaponKind.Launcher ? ("rpg", "rpg") : spec.Long ? ("2h", "2h") : ("1h", "1h");
		if ( game == RageGame.Rdr2 ) return spec is null || !spec.Gun ? ("core", null) : spec.Long ? ("longarms", null) : ("shortarms", null);
		if ( game == RageGame.Rdr1 ) return spec is null || !spec.Gun ? ("hnd", null) : spec.Long ? ("rfl", "rfl") : ("ptl", "ptl");
		if ( spec is null || spec.Melee ) return ("unarmed", null);
		if ( spec.Thrown ) return ("unarmed", null);
		return spec.Kind switch
		{
			WeaponKind.Pistol => ("pistol", "pistol"),
			WeaponKind.Smg => ("pistol", "uzi"),
			WeaponKind.Shotgun => ("rifle", "shotgun"),
			WeaponKind.Launcher => ("rifle", "rocket"),
			WeaponKind.Rifle when spec.Automatic => ("rifle", "ak47"),
			_ => ("rifle", "rifle")
		};
	}

	/// <summary>Which file has the animations of one kind of cover, and what they're called: waiting, looking and firing blind.</summary>
	internal static (string[] Files, string Wait, string Look, string Blind) Names( RageGame game, CoverKind kind, WeaponSpec spec )
	{
		var (hold, blind) = Hands( game, spec );
		if ( game == RageGame.GtaIv )
			// Someone who can't see round it has nothing to look at, and high walls can't be fired over
			return ([$"cover_{(kind.Left ? "l" : "r")}_{(kind.High ? "high" : "low")}_{(kind.Edge ? "corner" : "centre")}"], $"{hold}_idle", kind.Edge || !kind.High ? $"{hold}_peek" : null, blind is not null && (kind.Edge || !kind.High) ? $"{blind}_blindfire" : null);
		if ( game == RageGame.GtaV )
		{
			var side = kind.Left ? "l" : "r";
			var idle = $"{(kind.High ? "high" : "low")}_idle_{side}";
			return ([$"cover@move@base@{hold}", $"cover@weapon@{blind ?? hold}"], idle, kind.Edge || !kind.High ? $"{idle}_peek" : null,
				blind is null || kind.High && !kind.Edge ? null : $"blindfire_{(kind.High ? "hi" : "low")}_{side}_aim_med{(kind.Edge && !kind.High ? "_edge" : "")}");
		}
		if ( game == RageGame.Rdr2 )
		{
			// Each of its files has one thing to do in it, and its name says all there is to say. Nobody fires blind in this one.
			var way = $"mech_cover@loco@arthur@{hold}@base@{(kind.High ? "high" : "low")}@{(kind.Left ? "left" : "right")}{(hold == "core" ? "" : "@righthand")}@no_lean";
			return ([$"{way}@idle", way], "idle", kind.Edge ? "peek_side_loop" : kind.High ? null : "peek_up_loop", null);
		}
		var name = $"gent_{(kind.High ? "coh" : "col")}_{hold}_{(kind.Left ? "lft" : "rgt")}";
		var look = $"{name}_stn_{(kind.High ? "look_around" : "look_alert")}";
		return ([hold == "hnd" ? "gent_cov" : $"{hold}_cov", "gent_cov"], look, look, blind is not null && (kind.Edge || !kind.High) ? $"{name}_bln_mid_aim" : null);
	}

	/// <summary>Whether an animation in those files is one of them. They have many more, for every way in and out.</summary>
	public static bool Wanted( string name ) => name == "idle" || name.StartsWith( "peek_" ) || name.EndsWith( "_idle" ) || name.Contains( "_idle_" ) || name.EndsWith( "_aim_med" ) || name.EndsWith( "_aim_med_edge" ) || name.EndsWith( "_peek" ) || name.EndsWith( "_blindfire" ) || name.EndsWith( "_stn_look_around" ) || name.EndsWith( "_stn_look_alert" ) || name.EndsWith( "_bln_mid_aim" );

	/// <summary>Finds everything there is for what's in their hands.</summary>
	/// <param name="read">Finds an animation by its name in one of those files, or null.</param>
	public static CoverSet Build( RageGame game, WeaponSpec spec, Func<string, string[], RageClip> read )
	{
		var set = new CoverSet();
		foreach ( var high in new[] { false, true } )
			foreach ( var left in new[] { false, true } )
				foreach ( var edge in new[] { false, true } )
				{
					var kind = new CoverKind( high, left, edge );
					var (files, rest, look, blind) = Names( game, kind, spec );
					// Bare hands will do if there's nothing for what they hold
					var (barely, bare, _, _) = Names( game, kind, null );
					// GTA V has everybody wait the same way, and only their arms go by what's in them
					if ( game == RageGame.GtaV )
					{
						RageClip Whole( string name ) => name is null || read( name, barely ) is not { } body ? null : ReferenceEquals( files, barely ) || spec is null || read( name, files ) is not { } arms ? body : body.With( arms, MoveSet.Burden.Arms );
						if ( Whole( rest ) is { } wait ) set.moves[kind] = new( wait, false, Whole( look ), blind is null ? null : read( blind, files ), 0.5f );
						continue;
					}
					var found = read( rest, files ) ?? read( bare, barely );
					if ( found is null ) continue;
					// There's no looking round with a pistol, so that's bare hands' with the pistol where it is while waiting
					var looks = look is null ? null : read( look, files ) ?? (game == RageGame.Rdr2 && read( look, barely ) is { } round ? round.With( found, MoveSet.Burden.Arms ) : null);
					set.moves[kind] = new( found, game == RageGame.Rdr1, looks, blind is null ? null : read( blind, files ), game == RageGame.Rdr1 ? 0.4f : 0.5f );
				}
		return set;
	}
}
