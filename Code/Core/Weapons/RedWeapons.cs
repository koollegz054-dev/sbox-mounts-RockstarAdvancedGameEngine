using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Io;

namespace RageMounts.Core.Weapons;

/// <summary>
/// What there is to fight with in Red Dead Redemption 2. Its list has how hard and how fast each of them hits, and how many
/// rounds it holds. What it doesn't have is a model or a name anybody would know it by, so those are here.
/// </summary>
internal static class RedWeapons
{
	/// <summary>What the list is called in the game's archives, going by the hash of it.</summary>
	public const uint List = 0x132A7590;

	// The game's own names for these aren't known, only what they come to
	const string Rounds = "0x4b22373a", Feeds = "0x6d43951c", Holds = "0xd1e4788a", Times = "0x74012c30", Reach = "0x3eecc1f9", Loads = "0x71a5b05a", Pushes = "0x5acd20cc";

	const string Short = "mech_weapons_shortarms@base@weapon@", Long = "mech_weapons_longarms@base@weapon@";

	/// <param name="Type">What the list has it under.</param>
	/// <param name="Group">Where its animations are.</param>
	sealed record Known( string Type, string Title, string Model, WeaponKind Kind, string Group );

	static readonly Known[] All =
	[
		new( "WEAPON_REVOLVER_CATTLEMAN", "Cattleman Revolver", "w_revolver_cattleman01", WeaponKind.Pistol, Short + "cattleman" ),
		new( "WEAPON_REVOLVER_DOUBLEACTION", "Double-Action Revolver", "w_revolver_doubleaction01", WeaponKind.Pistol, Short + "doubleaction" ),
		new( "WEAPON_REVOLVER_SCHOFIELD", "Schofield Revolver", "w_revolver_schofield01", WeaponKind.Pistol, Short + "schofield" ),
		new( "WEAPON_PISTOL_VOLCANIC", "Volcanic Pistol", "w_pistol_volcanic01", WeaponKind.Pistol, Short + "volcanic" ),
		new( "WEAPON_PISTOL_MAUSER", "Mauser Pistol", "w_pistol_mauser01", WeaponKind.Pistol, Short + "mauser" ),
		new( "WEAPON_PISTOL_SEMIAUTO", "Semi-Automatic Pistol", "w_pistol_semiauto01", WeaponKind.Pistol, Short + "semiauto" ),
		new( "WEAPON_SHOTGUN_SAWEDOFF", "Sawed-Off Shotgun", "w_shotgun_sawed01", WeaponKind.Pistol, Short + "sawedoff" ),
		new( "WEAPON_REPEATER_CARBINE", "Carbine Repeater", "w_repeater_carbine01", WeaponKind.Rifle, Long + "carbine" ),
		new( "WEAPON_REPEATER_WINCHESTER", "Lancaster Repeater", "w_repeater_winchester01", WeaponKind.Rifle, Long + "winchester" ),
		new( "WEAPON_REPEATER_HENRY", "Litchfield Repeater", "w_repeater_henry01", WeaponKind.Rifle, Long + "henry" ),
		new( "WEAPON_RIFLE_VARMINT", "Varmint Rifle", "w_repeater_pumpaction01", WeaponKind.Rifle, Long + "repeater_pumpaction" ),
		new( "WEAPON_RIFLE_SPRINGFIELD", "Springfield Rifle", "w_rifle_springfield01", WeaponKind.Rifle, Long + "springfield" ),
		new( "WEAPON_RIFLE_BOLTACTION", "Bolt Action Rifle", "w_rifle_boltaction01", WeaponKind.Rifle, Long + "boltaction" ),
		new( "WEAPON_SNIPERRIFLE_ROLLINGBLOCK", "Rolling Block Rifle", "w_rifle_rollingblock01", WeaponKind.Sniper, Long + "rollingblock" ),
		new( "WEAPON_SNIPERRIFLE_CARCANO", "Carcano Rifle", "w_rifle_carcano01", WeaponKind.Sniper, Long + "carcano" ),
		new( "WEAPON_SHOTGUN_DOUBLEBARREL", "Double-Barreled Shotgun", "w_shotgun_doublebarrel01", WeaponKind.Shotgun, Long + "doublebarrel" ),
		new( "WEAPON_SHOTGUN_PUMP", "Pump-Action Shotgun", "w_shotgun_pumpaction01", WeaponKind.Shotgun, Long + "pump_action" ),
		new( "WEAPON_SHOTGUN_REPEATING", "Repeating Shotgun", "w_shotgun_repeating01", WeaponKind.Shotgun, Long + "repeating" ),
		new( "WEAPON_SHOTGUN_SEMIAUTO", "Semi-Auto Shotgun", "w_shotgun_semiauto01", WeaponKind.Shotgun, Long + "semiauto" ),
		new( "WEAPON_MELEE_KNIFE", "Hunting Knife", "w_melee_knife02", WeaponKind.Knife, "mech_melee@blade" ),
		new( "WEAPON_MELEE_HATCHET", "Hatchet", "w_melee_hatchet01", WeaponKind.Knife, "mech_melee@blade" ),
		new( "WEAPON_MELEE_MACHETE", "Machete", "w_melee_machete01", WeaponKind.Knife, "mech_melee@blade" ),
		new( "WEAPON_THROWN_THROWING_KNIVES", "Throwing Knife", "w_melee_knife01", WeaponKind.Blade, "knife" ),
		new( "WEAPON_THROWN_TOMAHAWK", "Tomahawk", "w_melee_tomahawk01", WeaponKind.Blade, "tomahawk" ),
		new( "WEAPON_THROWN_DYNAMITE", "Dynamite", "w_throw_dynamite01", WeaponKind.Grenade, "dynamite" ),
		new( "WEAPON_THROWN_MOLOTOV", "Fire Bottle", "w_throw_molotov01", WeaponKind.Fire, "molotov" )
	];

	/// <summary>What a gun comes with unless somebody has paid for better, and which of its bones each goes on. The game's list says which of them have which.</summary>
	static readonly (string Bone, string[] Names)[] Parts =
	[
		("WAPGrip", ["_grip1"]), ("WAPBarrel", ["_barrel01", "_barrel1"]), ("WAPSight1", ["_sight1"]), ("WAPClip", ["_stock1", "_mag1", "_clip1", "_clip"]), ("WAPScope", ["w_rifle_scope03"])
	];

	/// <summary>What the file is called that has the textures of a gun and everything that can be put on it.</summary>
	public static string FamilyOf( string model ) => model switch
	{
		"w_repeater_pumpaction01" => "rifle_varmint", "w_shotgun_sawed01" => "shotgun_sawedoff", _ => model[2..].TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' )
	};

	/// <param name="list">The game's own.</param>
	/// <param name="exists">Whether there's a model by a name.</param>
	public static IEnumerable<WeaponSpec> Read( byte[] list, Func<string, bool> exists )
	{
		var known = All.ToDictionary( x => RageHash.Of( x.Type ) );
		var found = new Dictionary<string, WeaponSpec>();
		foreach ( var one in new PsoFile( list ).Root.Items( "Infos" ).SelectMany( x => x.Items( "Infos" ) ) )
		{
			if ( !known.TryGetValue( one.Hashed( "Name" ), out var us ) || found.ContainsKey( us.Type ) || !exists( us.Model ) ) continue;
			var kind = us.Kind;
			var gun = us.Group.StartsWith( "mech_weapons", StringComparison.Ordinal );
			var damage = one.Items( Rounds ).FirstOrDefault() is { Exists: true } round ? round.Float( "Damage" ) : 0;
			var held = one.Items( Feeds ).FirstOrDefault() is { Exists: true } feed ? feed.Int( Holds, 1 ) : 1;
			var shot = one.Float( "BatchSpread" ) > 0;
			var comes = one.Items( "AttachPoints" ).Where( x => x.Items( "Components" ).Any( c => c.Bool( "Default" ) && c.Hashed( "Name" ) != 0 ) ).Select( x => x.Hashed( "AttachBone" ) ).ToHashSet();
			found[us.Type] = new( RageGame.Rdr2, us.Model, us.Type, us.Title, kind )
			{
				Damage = kind switch { WeaponKind.Knife => us.Title == "Hunting Knife" ? 45 : 60, WeaponKind.Blade => 150, _ => Math.Max( 0, damage ) },
				Interval = Math.Clamp( one.Inside( Times ).Float( "TimeBetweenShotsMin", 0.5f ), 0.1f, 3 ),
				Clip = Math.Clamp( gun ? held : 1, 1, 60 ),
				Most = gun ? kind == WeaponKind.Pistol && !shot ? 200 : shot ? 60 : 100 : 8,
				Range = kind == WeaponKind.Knife ? 1.6f : Math.Clamp( one.Inside( Reach ).Float( "WeaponRange", 60 ), 5, 1500 ),
				Spread = shot ? Math.Clamp( one.Float( "BatchSpread" ) * 57.3f, 1, 8 ) : kind == WeaponKind.Sniper ? 0.05f : kind == WeaponKind.Rifle ? 0.25f : 0.7f,
				Pellets = shot ? 8 : 1,
				Force = Math.Clamp( one.Inside( Pushes ).Float( "ForceHitPed", 100 ) * 0.6f, 1, 500 ),
				Blast = kind == WeaponKind.Grenade ? 6 : 0,
				Fuse = kind == WeaponKind.Grenade ? 3 : 0,
				Speed = 21,
				Quick = Math.Clamp( one.Inside( Loads ).Float( "AnimReloadRate", 1 ), 0.5f, 3 ),
				Group = us.Group, Parts = us.Group, Loading = $"{us.Group}_str",
				Sound = $"0x{one.Hashed( "Audio" ):x8}",
				Attached = [.. Parts.Where( x => comes.Contains( RageHash.Of( x.Bone ) ) ).Select( x => (x.Bone, Model: x.Names.Select( name => name[0] == '_' ? us.Model + name : name ).FirstOrDefault( exists )) ).Where( x => x.Model is not null )]
			};
		}
		// In the order they're in here, which is the one they come up in
		return All.Where( x => found.ContainsKey( x.Type ) ).Select( x => found[x.Type] );
	}
}
