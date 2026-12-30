using System;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Audio;

/// <summary>What happens in a fight that whoever is being played could say something about.</summary>
internal enum Moment { Menaces, Shoots, Hides, Brawls, Floors, Misses, Whistles, Bleeds, Wins, Slaughters, Rampages, Empty, Throws, Focused, Hunted, Horse, Animal, Cries, Screams, Strains, Loads }

/// <summary>Who it's with, as Red Dead has different things to say to each.</summary>
internal enum Rival { Somebody, Woman, Many, Law, Outlaws, Army, Mexicans }

/// <summary>
/// The voices of one of the games' leads. Each has a list of a few hundred things to say, sorted by what happens, and the
/// sounds they make when they're hurt are a voice of their own.
/// </summary>
/// <param name="Voice">What the game calls it.</param>
/// <param name="Angry">The one for when they've had enough, or null if there's only one.</param>
/// <param name="Strain">For the effort of a blow, or null.</param>
internal sealed record LeadLines( string Voice, string Angry, string Cry, string Strain )
{
	/// <summary>The voices of who's played, or null if it isn't one of the leads.</summary>
	/// <param name="pick">Any number. Niko has a few that only cry out, and it's one of those.</param>
	public static LeadLines Of( RageGame game, string model, int pick = 0 )
	{
		var name = model?.ToLowerInvariant() ?? "";
		if ( game == RageGame.GtaIv ) return name is "player" or "ig_niko" or "cs_niko" ? new( "NIKO_NORMAL", "NIKO_ANGRY", $"NIKO_{1 + Math.Abs( pick % 15 ):00}", null ) : null;
		if ( game == RageGame.GtaV ) return name switch { "player_zero" => Five( "MICHAEL" ), "player_one" => Five( "FRANKLIN" ), "player_two" => Five( "TREVOR" ), _ => null };
		if ( game == RageGame.Rdr2 ) return name switch { "player_zero" => new( "ARTHUR", null, "PAIN_ARTHUR", "PAIN_ARTHUR" ), "player_three" or "cs_johnmarston" => new( "JOHN_PLAYER", null, "PAIN_JOHN", "PAIN_JOHN" ), _ => null };
		if ( game != RageGame.Rdr1 ) return null;
		if ( name.StartsWith( "player_jack" ) ) return new( "PLAYER_JACK", null, "PAIN_JACK", null );
		return name.StartsWith( "player" ) ? new( "PLAYER", null, "PAIN_MARSTON", "VFX_MARSTON_01" ) : null;
	}

	static LeadLines Five( string who ) => new( $"{who}_NORMAL", $"{who}_ANGRY", $"PAIN_{who}", $"PAIN_{who}" );

	/// <summary>What the game calls that, best first. Red Dead has most of it twice, and what's "urgent" is what they shout.</summary>
	public static string[] Situations( RageGame game, Moment moment, Rival rival ) => moment switch
	{
		Moment.Cries => ["PAIN_LOW", "PAIN_HIGH"],
		Moment.Screams => ["PAIN_HIGH", "PAIN_LOW"],
		Moment.Strains => game switch { RageGame.GtaIv => [], RageGame.GtaV => ["MELEE_LARGE_GRUNT", "MELEE_SMALL_GRUNT"], RageGame.Rdr2 => ["EXERT_MELEE_HIGH", "EXERT_MELEE_LOW"], _ => ["EXERT_LOW", "EXERT_HIGH"] },
		_ => game switch { RageGame.GtaIv => Niko( moment ), RageGame.GtaV => Three( moment ), RageGame.Rdr2 => Morgan( moment, rival ), _ => Marston( moment, rival ) }
	};

	/// <summary>All three of them have the same list, each in their own words.</summary>
	static string[] Three( Moment moment ) => moment switch
	{
		Moment.Menaces => ["DRAW_GUN"],
		Moment.Shoots or Moment.Hides => ["SHOOT"],
		Moment.Brawls => ["FIGHT"],
		Moment.Floors => ["MELEE_KNOCK_DOWN", "STAY_DOWN"],
		Moment.Misses => ["GENERIC_CURSE_MED"],
		Moment.Whistles or Moment.Bleeds or Moment.Empty => ["GENERIC_CURSE_HIGH", "GENERIC_CURSE_MED"],
		Moment.Loads => ["RELOADING"],
		Moment.Throws => ["GENERIC_INSULT_HIGH", "GENERIC_INSULT_MED"],
		Moment.Wins => ["KILLED_ALL"],
		Moment.Rampages or Moment.Focused => ["BLIND_RAGE"],
		Moment.Hunted => ["CHASED_BY_POLICE"],
		_ => []
	};

	/// <summary>
	/// What Arthur has to say, and John after him, who doesn't have all of it. Most of it is there twice, for somebody
	/// decent and for somebody who isn't, which is what a star stands for.
	/// </summary>
	static string[] Morgan( Moment moment, Rival rival ) => moment switch
	{
		Moment.Menaces => rival switch { Rival.Law => ["PLAYER_TAUNT_LAW_*_NEAR"], Rival.Woman => ["MELEE_ANTAGONIZE_FEMALE"], _ => ["MELEE_ANTAGONIZE_MALE"] },
		Moment.Shoots => rival switch { Rival.Law => ["PLAYER_TAUNT_LAW_*_NEAR"], Rival.Many => ["PLAYER_TAUNT_MULTIPLE_ENEMIES_*_NEAR"], _ => ["PLAYER_TAUNT_SINGLE_ENEMY_*_NEAR"] },
		Moment.Hides => ["PLAYER_PSYCHING_IN_COVER", "GUNFIGHT_MULTIPLE_ENEMIES_MUTTER"],
		Moment.Brawls => ["PLAYER_MELEE_SINGLE_*", "FIGHT"],
		Moment.Floors => ["MELEE_KNOCK_DOWN"],
		Moment.Misses => ["MISSED_TARGET", "GENERIC_CURSE_MED"],
		Moment.Whistles => rival == Rival.Law ? ["LAW_NEAR_MISS_ON_PLAYER_*"] : ["PLAYER_NEAR_MISS", "NARROWLY_MISSED"],
		Moment.Bleeds => rival == Rival.Many ? ["PLAYER_GOT_HIT_MULTIPLE_*"] : ["PLAYER_GOT_HIT_SINGLE_*"],
		Moment.Wins => ["WON_FIGHT"],
		Moment.Empty => ["OUT_OF_AMMO", "GENERIC_CURSE_HIGH"],
		Moment.Throws => ["PLAYER_TAUNT_MULTIPLE_ENEMIES_*_FAR"],
		Moment.Focused => ["PLAYER_GAVE_HIT_MULTIPLE_*", "PLAYER_GAVE_HIT_SINGLE_*"],
		Moment.Hunted => ["PLAYER_TAUNT_LAW_*_FAR"],
		Moment.Horse => ["KILLED_INNOCENT_HORSE"],
		_ => []
	};

	static string[] Niko( Moment moment ) => moment switch
	{
		Moment.Menaces => ["PULL_GUN"],
		Moment.Shoots or Moment.Hides or Moment.Throws => ["SHOOT"],
		Moment.Brawls => ["FIGHT"],
		Moment.Floors => ["MELEE_KNOCK_DOWN", "STAY_DOWN"],
		Moment.Misses or Moment.Bleeds or Moment.Empty => ["GENERIC_CURSE"],
		Moment.Wins => ["KILLED_ALL"],
		Moment.Rampages => ["MISSION_BLIND_RAGE", "SHOOT"],
		Moment.Hunted => ["CHASED"],
		_ => []
	};

	static string[] Marston( Moment moment, Rival rival ) => moment switch
	{
		Moment.Menaces => rival switch
		{
			Rival.Law => ["PLAYER_TAUNT_LAW"],
			Rival.Outlaws => ["PLAYER_TAUNT_CRIMINAL"],
			Rival.Woman => ["PLAYER_TAUNT_GENERIC_F"],
			_ => ["PLAYER_TAUNT_GENERIC_M"]
		},
		Moment.Shoots => rival switch
		{
			Rival.Law => ["PLAYER_GUNFIGHT_LAW"],
			Rival.Outlaws => ["PLAYER_GUNFIGHT_OUTLAWS"],
			Rival.Army => ["PLAYER_GUNFIGHT_ARMY"],
			Rival.Mexicans => ["PLAYER_GUNFIGHT_SPANISH"],
			Rival.Many => ["PLAYER_GUNFIGHT_MULTIPLE_ENEMIES_SHOUT"],
			_ => ["PLAYER_GUNFIGHT_SINGLE_ENEMY"]
		},
		Moment.Hides => ["PLAYER_GUNFIGHT_MULTIPLE_ENEMIES_MUTTER"],
		Moment.Brawls => ["PLAYER_KNIFE_FIGHTING_URGENT", "PLAYER_TAUNT_URGENT"],
		Moment.Floors => ["PLAYER_TAUNT_URGENT"],
		Moment.Misses => ["PLAYER_MISSED_TARGET_URGENT", "PLAYER_MISSED_TARGET"],
		Moment.Whistles => ["PLAYER_NARROWLY_MISSED_URGENT", "PLAYER_NARROWLY_MISSED"],
		Moment.Bleeds => ["PLAYER_SHOT_RESPONSE_SHOUT", "PLAYER_SHOT_RESPONSE_SELF"],
		Moment.Wins => ["PLAYER_KILLED_EVERYONE"],
		Moment.Slaughters => rival == Rival.Woman ? ["PLAYER_SHOOTING_UNARMED_F"] : ["PLAYER_SHOOTING_UNARMED_M"],
		Moment.Rampages => ["PLAYER_RED_MIST_DESCENDS"],
		Moment.Empty => ["PLAYER_OUT_OF_AMMO_URGENT", "PLAYER_OUT_OF_AMMO"],
		Moment.Throws => ["PLAYER_THROWING_MISSILE_URGENT", "PLAYER_THROWING_MISSILE"],
		Moment.Focused => ["PLAYER_POST_DEADEYE_URGENT", "PLAYER_POST_DEADEYE"],
		Moment.Hunted => ["PLAYER_FLEEING_URGENT", "PLAYER_FLEEING"],
		Moment.Horse => ["PLAYER_KILLED_INNOCENT_HORSE"],
		Moment.Animal => ["PLAYER_SHOOT_WILD_ANIMAL"],
		_ => []
	};
}
