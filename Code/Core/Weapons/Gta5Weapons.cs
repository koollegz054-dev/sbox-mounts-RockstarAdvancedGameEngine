using System;
using System.Collections.Generic;
using System.Linq;
using RageMounts.Core.Graphics;
using RageMounts.Core.Hud;
using RageMounts.Core.Io;

namespace RageMounts.Core.Weapons;

/// <summary>
/// GTA V's weapons, which it lists in weapons.meta, and says elsewhere which animations go with each and what its magazine
/// looks like.
/// </summary>
internal sealed class Gta5Weapons
{
	/// <summary>What the game calls them on screen, for when its texts can't be read.</summary>
	static readonly Dictionary<string, string> Titles = new( StringComparer.OrdinalIgnoreCase )
	{
		["WEAPON_KNIFE"] = "Knife", ["WEAPON_NIGHTSTICK"] = "Nightstick", ["WEAPON_HAMMER"] = "Hammer", ["WEAPON_BAT"] = "Baseball Bat", ["WEAPON_GOLFCLUB"] = "Golf Club", ["WEAPON_CROWBAR"] = "Crowbar",
		["WEAPON_PISTOL"] = "Pistol", ["WEAPON_COMBATPISTOL"] = "Combat Pistol", ["WEAPON_APPISTOL"] = "AP Pistol", ["WEAPON_PISTOL50"] = "Pistol .50", ["WEAPON_STUNGUN"] = "Stun Gun",
		["WEAPON_MICROSMG"] = "Micro SMG", ["WEAPON_SMG"] = "SMG", ["WEAPON_ASSAULTSMG"] = "Assault SMG", ["WEAPON_ASSAULTRIFLE"] = "Assault Rifle", ["WEAPON_CARBINERIFLE"] = "Carbine Rifle",
		["WEAPON_ADVANCEDRIFLE"] = "Advanced Rifle", ["WEAPON_MG"] = "MG", ["WEAPON_COMBATMG"] = "Combat MG", ["WEAPON_PUMPSHOTGUN"] = "Pump Shotgun", ["WEAPON_SAWNOFFSHOTGUN"] = "Sawed-Off Shotgun",
		["WEAPON_ASSAULTSHOTGUN"] = "Assault Shotgun", ["WEAPON_BULLPUPSHOTGUN"] = "Bullpup Shotgun", ["WEAPON_SNIPERRIFLE"] = "Sniper Rifle", ["WEAPON_HEAVYSNIPER"] = "Heavy Sniper",
		["WEAPON_GRENADELAUNCHER"] = "Grenade Launcher", ["WEAPON_RPG"] = "RPG", ["WEAPON_MINIGUN"] = "Minigun", ["WEAPON_GRENADE"] = "Grenade", ["WEAPON_STICKYBOMB"] = "Sticky Bomb", ["WEAPON_MOLOTOV"] = "Molotov",
		["WEAPON_SNSPISTOL"] = "SNS Pistol", ["WEAPON_HEAVYPISTOL"] = "Heavy Pistol", ["WEAPON_VINTAGEPISTOL"] = "Vintage Pistol", ["WEAPON_MARKSMANPISTOL"] = "Marksman Pistol",
		["WEAPON_REVOLVER"] = "Heavy Revolver", ["WEAPON_DOUBLEACTION"] = "Double-Action Revolver", ["WEAPON_RAYPISTOL"] = "Up-n-Atomizer", ["WEAPON_CERAMICPISTOL"] = "Ceramic Pistol",
		["WEAPON_NAVYREVOLVER"] = "Navy Revolver", ["WEAPON_GADGETPISTOL"] = "Perico Pistol", ["WEAPON_FLAREGUN"] = "Flare Gun", ["WEAPON_MACHINEPISTOL"] = "Machine Pistol", ["WEAPON_MINISMG"] = "Mini SMG",
		["WEAPON_COMBATPDW"] = "Combat PDW", ["WEAPON_TECPISTOL"] = "Tactical SMG", ["WEAPON_GUSENBERG"] = "Gusenberg Sweeper", ["WEAPON_RAYCARBINE"] = "Unholy Hellbringer",
		["WEAPON_SPECIALCARBINE"] = "Special Carbine", ["WEAPON_BULLPUPRIFLE"] = "Bullpup Rifle", ["WEAPON_COMPACTRIFLE"] = "Compact Rifle", ["WEAPON_MILITARYRIFLE"] = "Military Rifle",
		["WEAPON_HEAVYRIFLE"] = "Heavy Rifle", ["WEAPON_TACTICALRIFLE"] = "Service Carbine", ["WEAPON_BATTLERIFLE"] = "Battle Rifle", ["WEAPON_MUSKET"] = "Musket", ["WEAPON_HEAVYSHOTGUN"] = "Heavy Shotgun",
		["WEAPON_DBSHOTGUN"] = "Double Barrel Shotgun", ["WEAPON_AUTOSHOTGUN"] = "Sweeper Shotgun", ["WEAPON_COMBATSHOTGUN"] = "Combat Shotgun", ["WEAPON_MARKSMANRIFLE"] = "Marksman Rifle",
		["WEAPON_PRECISIONRIFLE"] = "Precision Rifle", ["WEAPON_RAYMINIGUN"] = "Widowmaker", ["WEAPON_FIREWORK"] = "Firework Launcher", ["WEAPON_RAILGUN"] = "Railgun", ["WEAPON_RAILGUNXM3"] = "Railgun",
		["WEAPON_HOMINGLAUNCHER"] = "Homing Launcher", ["WEAPON_COMPACTLAUNCHER"] = "Compact Grenade Launcher", ["WEAPON_EMPLAUNCHER"] = "Compact EMP Launcher", ["WEAPON_PROXMINE"] = "Proximity Mine",
		["WEAPON_PIPEBOMB"] = "Pipe Bomb", ["WEAPON_SNOWBALL"] = "Snowball", ["WEAPON_DAGGER"] = "Antique Cavalry Dagger", ["WEAPON_BOTTLE"] = "Broken Bottle", ["WEAPON_HATCHET"] = "Hatchet",
		["WEAPON_STONE_HATCHET"] = "Stone Hatchet", ["WEAPON_KNUCKLE"] = "Knuckle Duster", ["WEAPON_MACHETE"] = "Machete", ["WEAPON_FLASHLIGHT"] = "Flashlight", ["WEAPON_SWITCHBLADE"] = "Switchblade",
		["WEAPON_POOLCUE"] = "Pool Cue", ["WEAPON_WRENCH"] = "Pipe Wrench", ["WEAPON_BATTLEAXE"] = "Battle Axe", ["WEAPON_CANDYCANE"] = "Candy Cane"
	};

	sealed record Rounds( string Model, int Most, float Speed, float Fuse, string Bursts );

	readonly Dictionary<string, Rounds> rounds = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Model, string Bone)> pieces = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Uses, string Loads, string Walks)> moves = new( StringComparer.OrdinalIgnoreCase );
	readonly List<MetaText> listed = [];

	/// <summary>The files of moves for things that are thrown or swung go by names that aren't those of files.</summary>
	static string FileOf( string set ) => set?.ToLowerInvariant() switch
	{
		"wpn_thrown_grenade" or "wpn_thrown_sticky_bomb" => "weapons@projectile@", "wpn_thrown_molotov" => "weapons@projectile@molotov", "weapon@w_pi_stungun" => "weapons@pistol@stun_gun", var other => other
	};

	/// <summary>Adds a weapons.meta. The game's updates have newer ones, and its additions ones of their own.</summary>
	public void AddWeapons( string text )
	{
		foreach ( var part in MetaText.Read( text ).Items( "Infos" ).SelectMany( x => x.Items( "Infos" ) ) )
			if ( part.Mark( "type" ) is "CWeaponInfo" ) listed.Add( part );
			else if ( part.Mark( "type" ).StartsWith( "CAmmo", StringComparison.Ordinal ) && part["Name"].Text is { Length: > 0 } name )
				rounds[name] = new( part["Model"].Text.ToLowerInvariant(), (int)part["AmmoMax"].Number( 100 ), part["LaunchSpeed"].Number(), part["LifeTime"].Number(), part["Explosion"]["Default"].Text );
	}

	/// <summary>Adds a weaponcomponents.meta: magazines, scopes and so on.</summary>
	public void AddPieces( string text )
	{
		var root = MetaText.Read( text );
		foreach ( var part in root.Items( "Infos" ).Concat( root.Items( "Data" ) ).SelectMany( x => x.Inside.Count > 0 && x["Name"].Text.Length > 0 ? [x] : x.Items( "Infos" ) ) )
			if ( part["Name"].Text is { Length: > 0 } name && part["Model"].Text is { Length: > 0 } model ) pieces[name] = (model.ToLowerInvariant(), part["AttachBone"].Text);
	}

	/// <summary>Adds a weaponanimations.meta.</summary>
	public void AddMoves( string text )
	{
		foreach ( var set in MetaText.Read( text ).Items( "WeaponAnimationsSets" ).Where( x => x.Mark( "key" ) == "Default" ) )
			foreach ( var one in set.Items( "WeaponAnimations" ) )
				if ( one["WeaponClipSetHash"].Text is { Length: > 0 } moving ) moves[one.Mark( "key" )] = (moving, one["WeaponClipSetStreamedHash"].Text, one["MotionClipSetHash"].Text);
	}

	/// <param name="called">What the game's texts have for a label, or null.</param>
	/// <param name="exists">Whether there's a model by a name.</param>
	public IEnumerable<WeaponSpec> All( Func<string, string> called, Func<string, bool> exists )
	{
		var found = new Dictionary<string, WeaponSpec>( StringComparer.OrdinalIgnoreCase );
		foreach ( var part in listed )
		{
			string type = part["Name"].Text, model = part["Model"].Text.ToLowerInvariant();
			// The same models are also used for what cars and helicopters shoot
			if ( model.Length == 0 || part["HumanNameHash"].Text is "" or "WT_INVALID" || !exists( model ) || KindOf( part ) is not { } kind ) continue;
			if ( found.TryGetValue( model, out var other ) && other.Type != type ) continue;
			var ammunition = rounds.GetValueOrDefault( part["AmmoInfo"].Mark( "ref" ) );
			var flags = part["WeaponFlags"].Text.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			var burst = ammunition?.Bursts is { Length: > 0 } own and not "DONTCARE" ? own : part["Explosion"]["Default"].Text;
			var pellets = kind == WeaponKind.Shotgun ? (int)Math.Clamp( part["BulletsInBatch"].Number( 8 ), 1, 30 ) : 1;
			var (uses, loads, walks) = moves.GetValueOrDefault( type );
			var group = FileOf( uses );
			var name = part["HumanNameHash"].Text;
			found[model] = new( RageGame.GtaV, model, type, called?.Invoke( name ) ?? TitleOf( type ), kind )
			{
				Damage = kind switch { WeaponKind.Knife => 45, WeaponKind.Club => 35, _ => Math.Max( 0, part["Damage"].Number( 20 ) ) },
				Interval = Math.Clamp( part["TimeBetweenShots"].Number( 0.4f ), 0.03f, 5 ),
				// One shot for every press is only how its lighter guns are
				Automatic = flags.Contains( "Automatic" ),
				Clip = (int)Math.Clamp( part["ClipSize"].Number( 1 ), 1, 9999 ),
				Most = Math.Max( 0, ammunition?.Most ?? 0 ),
				Range = kind is WeaponKind.Knife or WeaponKind.Club ? 1.6f : Math.Clamp( part["WeaponRange"].Number( 100 ), 5, 1500 ),
				Spread = pellets > 1 ? Math.Clamp( part["BatchSpread"].Number( 0.05f ) * 57.3f, 1, 8 ) : kind == WeaponKind.Sniper ? 0.04f : Math.Clamp( part["AccuracySpread"].Number( 1.5f ) * 0.35f, 0.02f, 4 ),
				Pellets = pellets,
				Force = Math.Clamp( part["ForceHitPed"].Number( 125 ) * 0.6f, 1, 500 ),
				Blast = burst switch { "GRENADE" or "GRENADELAUNCHER" or "STICKYBOMB" or "ROCKET" or "BIRD_CRAP" => 6, _ => kind == WeaponKind.Launcher ? 6 : 0 },
				// A sticky bomb waits to be told, which nobody can do here
				Fuse = burst == "STICKYBOMB" ? 3 : kind == WeaponKind.Grenade ? Math.Clamp( ammunition?.Fuse ?? 0, 0, 10 ) : 0,
				Speed = kind switch { WeaponKind.Launcher => ammunition?.Speed > 100 ? 60 : 32, _ => 21 },
				Quick = Math.Clamp( part["AnimReloadRate"].Number( 1 ), 0.4f, 3 ),
				Group = group, Parts = group, Loading = loads, Carrying = walks,
				Wheel = FiveDial.Named( part["WheelSlot"].Text ),
				Rated = part["HudDamage"].Number( -1 ) is >= 0 and var hurts ? (hurts, part["HudSpeed"].Number(), part["HudAccuracy"].Number(), part["HudRange"].Number()) : null,
				Sound = part["Audio"].Text,
				Flash = part["Fx"]["FlashFx"].Text,
				Missile = kind == WeaponKind.Launcher && ammunition?.Model is { Length: > 0 } missile && exists( missile ) ? missile : null,
				Attached = [.. Attached( part ).Where( x => exists( x.Model ) )]
			};
		}
		return found.Values;
	}

	/// <summary>What a weapon comes with, and which of its bones each goes on.</summary>
	IEnumerable<(string Bone, string Model)> Attached( MetaText part )
	{
		foreach ( var place in part.Items( "AttachPoints" ) )
			foreach ( var one in place.Items( "Components" ) )
				if ( one["Default"].Is && pieces.TryGetValue( one["Name"].Text, out var piece ) ) { yield return (place["AttachBone"].Text, piece.Model); break; }
	}

	static WeaponKind? KindOf( MetaText part ) => part["Group"].Text switch
	{
		"GROUP_PISTOL" or "GROUP_STUNGUN" => WeaponKind.Pistol,
		"GROUP_SMG" => WeaponKind.Smg,
		"GROUP_RIFLE" or "GROUP_MG" => WeaponKind.Rifle,
		"GROUP_SHOTGUN" => WeaponKind.Shotgun,
		"GROUP_SNIPER" => WeaponKind.Sniper,
		// The minigun is among the heavy ones, but it's fired like any other gun
		"GROUP_HEAVY" => part["FireType"].Text == "PROJECTILE" ? part["DamageType"].Text == "EXPLOSIVE" ? WeaponKind.Launcher : null : WeaponKind.Rifle,
		"GROUP_THROWN" => part["DamageType"].Text switch { "FIRE" => WeaponKind.Fire, "EXPLOSIVE" => WeaponKind.Grenade, _ => null },
		"GROUP_MELEE" => part["Name"].Text is var name && (name.Contains( "KNIFE" ) || name.Contains( "DAGGER" ) || name.Contains( "HATCHET" ) || name.Contains( "MACHETE" ) || name.Contains( "BOTTLE" ) || name.Contains( "SWITCHBLADE" )) ? WeaponKind.Knife : WeaponKind.Club,
		_ => null
	};

	static string TitleOf( string type ) => Titles.TryGetValue( type, out var known ) ? known
		: type.EndsWith( "_MK2", StringComparison.OrdinalIgnoreCase ) && Titles.TryGetValue( type[..^4], out var older ) ? $"{older} Mk II" : Plain( type );

	static string Plain( string type )
	{
		var words = type.Replace( "WEAPON_", "" ).ToLowerInvariant().Split( '_', StringSplitOptions.RemoveEmptyEntries );
		return string.Join( ' ', words.Select( x => char.ToUpperInvariant( x[0] ) + x[1..] ) );
	}
}
