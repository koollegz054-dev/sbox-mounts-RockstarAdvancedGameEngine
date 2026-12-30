using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RageMounts.Core.Animation;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Weapons;

internal enum WeaponKind { Pistol, Smg, Rifle, Shotgun, Sniper, Launcher, Grenade, Fire, Blade, Knife, Club }

/// <summary>What one weapon does, from its game's own files. In seconds, metres and out of a hundred health.</summary>
/// <param name="Model">The model it's drawn as.</param>
/// <param name="Type">What its game calls it.</param>
internal sealed record WeaponSpec( RageGame Game, string Model, string Type, string Title, WeaponKind Kind )
{
	public float Damage { get; init; } = 20;
	/// <summary>Seconds from one shot to the next.</summary>
	public float Interval { get; init; } = 0.3f;
	/// <summary>Whether it goes on firing for as long as the trigger's held.</summary>
	public bool Automatic { get; init; }
	/// <summary>How many it holds, and how many more somebody can carry.</summary>
	public int Clip { get; init; } = 1;
	public int Most { get; init; } = 100;
	public float Range { get; init; } = 60;
	/// <summary>How far to either side a shot can go, in degrees.</summary>
	public float Spread { get; init; } = 1;
	public int Pellets { get; init; } = 1;
	/// <summary>How hard it pushes what it hits, as its game counts that.</summary>
	public float Force { get; init; } = 50;
	/// <summary>What it blows up with, as metres it reaches. Nothing for what doesn't.</summary>
	public float Blast { get; init; }
	/// <summary>Seconds until it goes off by itself, or nothing for when it lands.</summary>
	public float Fuse { get; init; }
	/// <summary>How fast it's thrown or launched, in metres a second.</summary>
	public float Speed { get; init; }
	/// <summary>How much quicker than the animation a reload goes.</summary>
	public float Quick { get; init; } = 1;
	/// <summary>Whether firing it puts in the next round too, for the ones that hold only one.</summary>
	public bool LoadsItself { get; init; }
	/// <summary>The file its animations are in, and the one that has the gun's own moving parts.</summary>
	public string Group { get; init; }
	public string Parts { get; init; }
	/// <summary>What the game's list of sounds has it under.</summary>
	public string Sound { get; init; }
	/// <summary>The effect at its muzzle, as its game calls it.</summary>
	public string Flash { get; init; }
	/// <summary>The model of what it launches, if that's another.</summary>
	public string Missile { get; init; }
	/// <summary>Models of its own that go on it, as GTA V's magazines, and which of its bones each goes on.</summary>
	public (string Bone, string Model)[] Attached { get; init; } = [];

	/// <summary>The sets of animations GTA V reloads it with and walks about with, if it says.</summary>
	public string Loading { get; init; }
	public string Carrying { get; init; }
	/// <summary>Which part of GTA V's wheel it's in, clockwise from the top, and how good the game says it is there: how hard and fast it hits, how straight and how far. Out of 100.</summary>
	public int? Wheel { get; init; }
	public (float Damage, float Rate, float Aim, float Range)? Rated { get; init; }

	public bool Thrown => Kind is WeaponKind.Grenade or WeaponKind.Fire or WeaponKind.Blade;
	public bool Melee => Kind is WeaponKind.Knife or WeaponKind.Club;
	public bool Gun => !Thrown && !Melee;
	/// <summary>Whether it's one of those with a belt on their back that nobody ever has to reload.</summary>
	public bool Endless => Gun && (Clip >= 1000 || Type?.Contains( "MINIGUN", StringComparison.OrdinalIgnoreCase ) == true);
	public bool Long => Kind is WeaponKind.Rifle or WeaponKind.Shotgun or WeaponKind.Sniper;
	public Carry Carry => Kind switch
	{
		WeaponKind.Launcher => Carry.Heavy,
		WeaponKind.Rifle or WeaponKind.Shotgun or WeaponKind.Sniper => Carry.Long,
		WeaponKind.Knife or WeaponKind.Club => Carry.Nothing,
		WeaponKind.Grenade or WeaponKind.Fire or WeaponKind.Blade => Carry.Thrown,
		_ => Carry.Pistol
	};
	/// <summary>Which of the number keys it's on.</summary>
	public int Slot => Kind switch
	{
		WeaponKind.Knife or WeaponKind.Club => 1, WeaponKind.Pistol => 2, WeaponKind.Shotgun => 3, WeaponKind.Smg => 4, WeaponKind.Rifle => 5, WeaponKind.Sniper => 6, WeaponKind.Launcher => 7, _ => 8
	};
}

/// <summary>What a weapon sounds like, as the names its game's list of sounds has for each. Nothing for what can't be heard.</summary>
internal sealed record WeaponVoice
{
	public uint Shot, Echo, Click, Shell, Draw, Away;
	/// <summary>Hitting somebody, or missing them.</summary>
	public uint Strike, Swing;
	/// <summary>A bullet going into somebody, and into their head.</summary>
	public uint Body, Head;
	/// <summary>Being lit, being thrown, going off, and what burns afterwards.</summary>
	public uint Light, Throw, Burst, Burn;
	/// <summary>For GTA V, whose animations only say which part of a reload is heard, what that is for this weapon.</summary>
	public IReadOnlyDictionary<uint, uint> Reload { get; init; }
	const uint Thud = 0x53099E5F;

	public IEnumerable<uint> All => new[] { Shot, Echo, Click, Shell, Draw, Away, Strike, Swing, Body, Head, Light, Throw, Burst, Burn }.Where( x => x != 0 ).Distinct();

	/// <param name="things">What everything in the game sounds like, by name. The first that has something is the one to go by.</param>
	/// <param name="script">What each of the game's sounds is made of.</param>
	public static WeaponVoice Of( WeaponSpec spec, IReadOnlyList<Audio.SoundTable> things, Audio.SoundScript script ) => spec?.Game == RageGame.GtaV ? Five( spec, things, script )
		: spec?.Game == RageGame.Rdr2 ? Red( spec, things, script ) : Of( spec, things, script.Has );

	/// <summary>
	/// The same for Red Dead Redemption 2. Its guns also have one list for whoever's playing. What its animations name is mostly
	/// "whatever this weapon has for that", so that's looked up here for each.
	/// </summary>
	/// <param name="spec">Null for bare hands.</param>
	public static WeaponVoice Red( WeaponSpec spec, IReadOnlyList<Audio.SoundTable> things, Audio.SoundScript script )
	{
		uint Real( uint sound ) => sound != 0 && script.Everything( sound ).Count > 0 ? sound : 0;
		uint Named( params string[] names ) => names.Select( RageHash.Of ).FirstOrDefault( x => Real( x ) != 0 );
		var thud = Named( "PUNCH_BODY_MASTER", "MELEE_COMBAT_HIT_FIST" );
		if ( spec is null ) return new() { Strike = thud };
		uint Link( uint thing, int at ) => things.FirstOrDefault( x => x.Has( thing ) )?.Link( thing, at ) ?? 0;
		// Other things in these lists have their names the wrong way round, but not the sounds they have
		uint Thing( uint thing, int at ) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness( Link( thing, at ) );
		var item = spec.Sound?.StartsWith( "0x", StringComparison.Ordinal ) == true && uint.TryParse( spec.Sound.AsSpan( 2 ), NumberStyles.HexNumber, null, out var named ) ? named : 0;
		var own = Thing( item, 4 );
		for ( var i = 0; i < Math.Min( Link( item, 8 ), 8 ); i++ ) if ( Link( item, 12 + i * 8 ) == RageHash.Of( "player" ) ) own = Thing( item, 16 + i * 8 );
		uint Sound( int at ) => Real( Link( own, at ) );
		var set = script.Set( Link( own, 68 ) );
		uint Of( uint what ) => Real( set.GetValueOrDefault( what ) );
		const uint reload = 0x23568AAE, draw = 0x9455112F, away = 0x7B48DBD3, thrown = 0x25904583, lit = 0x22B31A7C;
		var heard = new Dictionary<uint, uint>();
		foreach ( var (name, asks) in script.Borrowed() )
			if ( asks[0] == RageHash.Of( "weapon" ) )
				heard[name] = asks.Length == 2 && asks[1] == draw ? Sound( 184 ) : asks.Length == 2 && asks[1] == away ? Sound( 168 ) : asks.Length == 3 && asks[1] == reload ? Of( asks[2] ) : 0;
		return new()
		{
			Shot = spec.Gun ? Sound( 8 ) : 0, Shell = spec.Gun ? Sound( 44 ) : 0, Click = spec.Gun ? Of( RageHash.Of( "cock" ) ) is var click and not 0 ? click : Of( 0x0CD6EC91 ) : 0,
			Strike = spec.Melee || spec.Kind == WeaponKind.Blade ? Named( "KNIFE_STAB_MASTER" ) : thud, Swing = spec.Melee ? Named( "KNIFE_SLASH_MASTER" ) : Sound( 56 ),
			Body = Named( "BULLET_BODY_MASTER" ), Head = Named( "BULLET_BODY_MASTER" ),
			Throw = spec.Thrown ? spec.Kind == WeaponKind.Blade ? Named( "KNIFE_THROW_MASTER", "TOMAHAWK_THROW" ) : Of( thrown ) : 0, Light = spec.Thrown ? Of( lit ) : 0,
			// Which of its explosions sounds how is a list by their numbers, and these are what the dynamite's and the fire bottle's come to
			Burst = spec.Kind == WeaponKind.Fire ? Real( 0xB8C0C13B ) : spec.Blast > 0 ? Real( 0xF29F6E79 ) : 0,
			Reload = heard
		};
	}

	/// <summary>
	/// The same for GTA V, whose weapons each have a list of them for whoever's playing and another for everyone else.
	/// </summary>
	/// <param name="spec">Null for bare hands. What a fist sounds like is only known as part of what a pistol does.</param>
	public static WeaponVoice Five( WeaponSpec spec, IReadOnlyList<Audio.SoundTable> things, Audio.SoundScript script )
	{
		uint Link( uint thing, int at ) => things.FirstOrDefault( x => x.Has( thing ) )?.Link( thing, at ) ?? 0;
		// Plenty of them are there and have nothing in them
		uint Real( uint sound ) => sound != 0 && script.Everything( sound ).Count > 0 ? sound : 0;
		uint Named( params string[] names ) => names.Select( RageHash.Of ).FirstOrDefault( x => Real( x ) != 0 );
		uint Listed( string item )
		{
			var known = RageHash.Of( item );
			if ( !things.Any( x => x.Has( known ) ) ) return 0;
			var count = Math.Min( Link( known, 8 ), 16 );
			for ( var i = 0; i < count; i++ ) if ( Link( known, 12 + i * 8 ) == RageHash.Of( "PLAYER" ) ) return Link( known, 16 + i * 8 );
			return count > 0 ? Link( known, 16 ) : Link( known, 4 );
		}
		// What only came with an addition to the game sounds like the nearest thing that didn't
		var own = Listed( spec?.Sound ?? "AUDIO_ITEM_UNARMED" ) is var found and not 0 ? found : Listed( spec?.Kind switch
		{
			WeaponKind.Pistol => "AUDIO_ITEM_PISTOL", WeaponKind.Smg => "AUDIO_ITEM_SMG", WeaponKind.Shotgun => "AUDIO_ITEM_PUMPSHOTGUN", WeaponKind.Rifle => "AUDIO_ITEM_CARBINERIFLE", WeaponKind.Sniper => "AUDIO_ITEM_SNIPERRIFLE",
			WeaponKind.Launcher => "AUDIO_ITEM_RPG", WeaponKind.Knife => "AUDIO_ITEM_KNIFE", WeaponKind.Club => "AUDIO_ITEM_BAT", _ => "AUDIO_ITEM_GRENADE"
		} );
		if ( spec is null ) return new() { Strike = Real( Thud ) };
		uint Sound( params int[] places ) => places.Select( x => Real( Link( own, x ) ) ).FirstOrDefault( x => x != 0 );
		var gun = spec?.Gun == true;
		return new()
		{
			Shot = !gun ? 0 : spec.Automatic ? Sound( 16, 8 ) : Sound( 8, 16 ), Echo = gun ? Sound( 36, 20 ) : 0, Shell = gun ? Sound( 44 ) : 0,
			Click = gun ? Named( spec.Carry == Carry.Pistol ? "PISTOL_DRY_FIRE_MASTER" : "RIFLE_DRY_FIRE_MASTER", "GUN_DRY_FIRE_MASTER" ) : 0,
			Strike = Sound( 56, 52 ), Swing = Sound( 48 ), Body = Sound( 140 ), Head = Sound( 140 ), Throw = spec?.Thrown == true ? Sound( 48, 8 ) : 0,
			Burst = spec?.Kind == WeaponKind.Fire ? Named( "MOLOTOV_EXPLOSION" ) : spec?.Blast > 0 ? Real( Link( RageHash.Of( "EXPLOSIONS_GRENADE" ), 8 ) ) : 0,
			Reload = script.Set( Link( own, 104 ) )
		};
	}

	/// <param name="things">What everything in the game sounds like, by name. The first that has something is the one to go by.</param>
	/// <param name="exists">Whether there's a sound by a name.</param>
	static WeaponVoice Of( WeaponSpec spec, IReadOnlyList<Audio.SoundTable> things, Func<uint, bool> exists )
	{
		uint Named( params string[] names ) => names.Select( RageHash.Of ).FirstOrDefault( exists );
		uint Linked( uint thing, int at ) => things.FirstOrDefault( x => x.Has( thing ) )?.Link( thing, at ) is { } found and not 0 && found != RageHash.Of( "NULL_SOUND" ) && exists( found ) ? found : 0;
		if ( spec is null || spec.Game == RageGame.GtaIv )
		{
			var known = RageHash.Of( spec?.Sound ?? "" );
			// What isn't listed sounds like the nearest thing that is
			if ( spec is not null && !things.Any( x => x.Has( known ) ) )
				known = RageHash.Of( spec.Kind switch { WeaponKind.Pistol => "w_glock", WeaponKind.Smg => "w_mp5", WeaponKind.Shotgun => "w_shotgun", WeaponKind.Rifle => "w_m4", WeaponKind.Sniper => "w_psg1", WeaponKind.Launcher => "rpg", WeaponKind.Knife => "w_knife", _ => "w_bat" } );
			return new()
			{
				Shot = Linked( known, 10 ), Echo = Linked( known, 14 ), Shell = Linked( known, 18 ), Swing = spec is null ? 0 : Linked( known, 22 ),
				Strike = spec is null ? Named( "MELEE_COMBAT_HIT_FIST", "ANIM_MELEE_PUNCH_TO_FACE" ) : Linked( known, 30 ),
				Click = Named( spec?.Kind switch
				{
					WeaponKind.Smg => "AUD_EVENT_MP5K_JAM", WeaponKind.Shotgun => "AUD_EVENT_SHOTGUN_JAM", WeaponKind.Rifle => "AUD_EVENT_AK47_JAM", WeaponKind.Sniper => "AUD_EVENT_RIFLE_JAM", WeaponKind.Launcher => "AUD_EVENT_ROCKET_LAUNCHER_JAM", _ => "AUD_EVENT_HANDGUN_JAM"
				} ),
				Draw = Named( "AUD_EVENT_GUN_UNHOLSTER" ), Away = Named( "AUD_EVENT_GUN_HOLSTER" ),
				Body = Named( "BULLET_IMPACT_HUMAN" ), Head = Named( "BULLET_IMPACT_HUMAN_HEADSHOT", "BULLET_IMPACT_HUMAN" ),
				Light = spec?.Kind == WeaponKind.Fire ? Named( "AUD_EVENT_MOLOTOV_LIGHT" ) : 0,
				Throw = spec?.Thrown == true ? Named( "ANIM_THROW_GRENADE_OVERARM" ) : 0,
				Burst = spec?.Kind == WeaponKind.Fire ? Named( "MOLOTOV_EXPLOSION" ) : spec?.Blast > 0 ? Named( "GRENADE", "MAIN_EXPLOSION" ) : 0
			};
		}

		var name = RageHash.Of( $"WEAPONS_{spec.Sound}" );
		if ( spec.Melee || spec.Kind == WeaponKind.Blade )
			return new()
			{
				Strike = spec.Kind == WeaponKind.Blade ? Named( "THROWING_KNIFE_FLESH_MASTER" ) : Linked( RageHash.Of( $"WEAPONS_{spec.Sound}" ), 8 ), Swing = Named( "KNIFE_ACTIONS_WHOOSH_MASTER" ), Throw = spec.Kind == WeaponKind.Blade ? Named( "KNIFE_THROW_MASTER" ) : 0,
				Draw = Named( "KNIFE_HOLSTER_DRAW_MASTER" ), Away = Named( "KNIFE_HOLSTER_REPLACE_MASTER" )
			};
		var pistol = spec.Carry == Carry.Pistol;
		var (fire, bang) = (spec.Kind == WeaponKind.Fire, spec.Kind == WeaponKind.Grenade);
		return new()
		{
			Shot = Linked( name, 16 ), Echo = Linked( name, 36 ), Click = Linked( name, 8 ),
			Draw = fire ? Named( "MOLOTOV_HOLSTER_DRAW_MASTER" ) : bang ? Named( "DYNAMITE_HOLSTER_DRAW_MASTER" ) : Named( pistol ? "REVOLVER_DRAW_MASTER" : "RIFLE_DRAW_MASTER" ),
			Away = fire ? Named( "MOLOTOV_HOLSTER_REPLACE_MASTER" ) : bang ? Named( "DYNAMITE_HOLSTER_REPLACE_MASTER" ) : Named( pistol ? "REVOLVER_HOLSTER_MASTER" : "RIFLE_HOLSTER_MASTER" ),
			Body = Named( "BULLET_HIT_BODY_MASTER" ), Head = Named( "BULLET_HIT_BODY_MASTER" ), Strike = Linked( RageHash.Of( pistol ? "WEAPONS_MELEE_PISTOL" : "WEAPONS_MELEE_RIFLE" ), 8 ),
			Light = fire || bang ? Named( "MOLOTOV_FUSE_IGNITE_MASTER" ) : 0,
			Throw = fire ? Named( "MOLOTOV_THROW_MASTER" ) : bang ? Named( "DYNAMITE_THROW_MASTER" ) : 0,
			Burst = fire ? Named( "MOLOTOV_EXPLOSION_MASTER" ) : spec.Blast > 0 ? Named( "DYNAMITE_CLOSE_EXPLOSION_MASTER" ) : 0
		};
	}

	/// <summary>What bare hands sound like in Red Dead Redemption.</summary>
	public static WeaponVoice Fists( IReadOnlyList<Audio.SoundTable> things ) => new() { Strike = things.FirstOrDefault( x => x.Has( RageHash.Of( "WEAPONS_MELEE_PUNCH" ) ) )?.Link( RageHash.Of( "WEAPONS_MELEE_PUNCH" ), 8 ) ?? 0 };

	/// <summary>The sound for something GTA V's animations say happens with this in hand.</summary>
	public uint Handled( uint what ) => Reload?.GetValueOrDefault( what, what ) ?? what;

	/// <summary>The sound for something RDR1's animations say happens. Most are the names of sounds, but not what's heard as shells land.</summary>
	public static uint Heard( Cue cue ) => cue.Name is not { } name || !name.StartsWith( "BULLET_SHELLS_", StringComparison.Ordinal ) ? cue.Sound : RageHash.Of( $"{name["BULLET_SHELLS_".Length..]}_SHELLS_MASTER" );
}

/// <summary>GTA IV's weapons, which it lists in WeaponInfo.xml. The episodes have lists of their own that add to it.</summary>
internal static class GtaWeapons
{
	/// <summary>What the game calls them on screen. The list only has names for programmers.</summary>
	static readonly Dictionary<string, string> Titles = new( StringComparer.OrdinalIgnoreCase )
	{
		["w_glock"] = "Pistol", ["w_eagle"] = "Combat Pistol", ["w_shotgun"] = "Pump Shotgun", ["w_pumpshot"] = "Combat Shotgun", ["w_uzi"] = "Micro SMG", ["w_mp5"] = "SMG",
		["w_ak47"] = "Assault Rifle", ["w_m4"] = "Carbine Rifle", ["w_psg1"] = "Combat Sniper", ["w_rifle"] = "Sniper Rifle", ["rpg"] = "Rocket Launcher", ["w_grenade"] = "Grenades",
		["w_molotov"] = "Molotov Cocktails", ["w_bat"] = "Baseball Bat", ["w_cue"] = "Pool Cue", ["w_knife"] = "Knife",
		["w_e1_cuehalf"] = "Broken Pool Cue", ["w_e1_glauncher"] = "Grenade Launcher", ["w_e1_sweeper"] = "Assault Shotgun", ["w_e1_sawnoff"] = "Sawn-off Shotgun", ["w_e1_cz75"] = "Automatic 9mm", ["w_e1_pipebomb"] = "Pipe Bombs",
		["w_e2_glauncher"] = "Grenade Launcher (Gay Tony)", ["w_e2_44amag"] = "Pistol .44", ["w_e2_aa12_exp"] = "Explosive Shotgun", ["w_e2_aa12"] = "Automatic Shotgun", ["w_e2_p90"] = "Assault SMG", ["w_e2_uzi"] = "Gold SMG",
		["w_e2_m249"] = "Advanced MG", ["w_e2_dsr1"] = "Advanced Sniper", ["w_e2_stickybomb"] = "Sticky Bombs", ["w_e2_eagle"] = "Combat Pistol (Gay Tony)"
	};

	/// <summary>Rounds that are carried to a launcher and aren't weapons themselves.</summary>
	static readonly string[] Ammunition = ["cj_rpg_rocket", "w_e1_grenade", "w_e2_grenade", "w_e2_rocket"];

	/// <param name="xml">A WeaponInfo.xml.</param>
	/// <param name="episode">Which episode it's from, or nothing.</param>
	public static IEnumerable<WeaponSpec> Read( string xml, string episode = "" )
	{
		foreach ( var block in (xml ?? "").Split( "<weapon ", StringSplitOptions.RemoveEmptyEntries ).Skip( 1 ) )
		{
			string Text( string name )
			{
				var at = block.IndexOf( $" {name}=\"", StringComparison.OrdinalIgnoreCase );
				if ( at < 0 ) at = block.StartsWith( $"{name}=\"", StringComparison.OrdinalIgnoreCase ) ? -1 : int.MinValue;
				if ( at == int.MinValue ) return "";
				at += name.Length + 3;
				var end = block.IndexOf( '"', at );
				return end < 0 ? "" : block[at..end];
			}
			float Number( string name, float otherwise ) => float.TryParse( Text( name ), NumberStyles.Float, CultureInfo.InvariantCulture, out var found ) && float.IsFinite( found ) ? found : otherwise;
			// What's after one of its parts begins, for names that are used more than once
			string Within( string part, string name )
			{
				var at = block.IndexOf( $"<{part} ", StringComparison.OrdinalIgnoreCase );
				var from = at < 0 ? -1 : block.IndexOf( $" {name}=\"", at, StringComparison.OrdinalIgnoreCase );
				var close = at < 0 ? -1 : block.IndexOf( '>', at );
				if ( from < 0 || from > close ) return "";
				from += name.Length + 3;
				return block[from..Math.Max( from, block.IndexOf( '"', from ) )];
			}

			string model = Text( "model" ).ToLowerInvariant(), type = Text( "type" ), slot = Text( "slot" ).ToUpperInvariant(), damage = Text( "damagetype" ).ToUpperInvariant();
			if ( model.Length == 0 || type.Length == 0 || slot.Length == 0 || Ammunition.Contains( model ) ) continue;
			WeaponKind? kind = slot switch
			{
				"HANDGUN" => WeaponKind.Pistol, "SMG" => WeaponKind.Smg, "SHOTGUN" => WeaponKind.Shotgun, "RIFLE" => WeaponKind.Rifle, "SNIPER" => WeaponKind.Sniper, "HEAVY" => WeaponKind.Launcher,
				"THROWN" => damage == "FIRE" ? WeaponKind.Fire : WeaponKind.Grenade,
				"MELEE" => block.Contains( "MELEE_BLADE", StringComparison.OrdinalIgnoreCase ) ? WeaponKind.Knife : WeaponKind.Club,
				_ => null
			};
			if ( kind is not { } what ) continue;
			// The higher this is the closer to each other its shots go. A sniper rifle has ten and a shotgun hardly any.
			var accuracy = Math.Max( 0.03f, Number( "accuracy", 0.5f ) );
			var pellets = what == WeaponKind.Shotgun ? (int)Math.Clamp( Number( "pellets", 8 ), 1, 30 ) : 1;
			var group = Within( "anim", "group" ).ToLowerInvariant();
			// It throws them as hard as it says, but a launcher says nothing
			var explodes = damage == "EXPLOSIVE";
			yield return new( RageGame.GtaIv, model, episode.Length == 0 ? type : $"{episode} {type}", Titles.GetValueOrDefault( model ) ?? Plain( model ), what )
			{
				Damage = what switch { WeaponKind.Knife => 40, WeaponKind.Club => 30,
					// Through a scope they do much more, and there's no other way to use one here
					WeaponKind.Sniper => Number( "fps", Number( "base", 75 ) ), _ => Number( "base", explodes ? 0 : 20 ) },
				Interval = Math.Clamp( Number( "timebetweenshots", what is WeaponKind.Launcher ? 800 : 400 ) / 1000, 0.03f, 5 ),
				Automatic = what is not (WeaponKind.Knife or WeaponKind.Club or WeaponKind.Grenade or WeaponKind.Fire or WeaponKind.Launcher),
				Clip = Math.Max( 1, (int)Number( "clipsize", 1 ) ),
				Most = Math.Max( 0, (int)Number( "ammomax", 100 ) ),
				Range = Number( "weaponrange", what is WeaponKind.Knife or WeaponKind.Club ? 1.6f : 100 ),
				Spread = pellets > 1 ? Math.Clamp( 0.5f / accuracy, 1.5f, 8 ) : Math.Clamp( 0.45f / accuracy, 0.02f, 3 ),
				Pellets = pellets,
				Force = Math.Clamp( float.TryParse( Within( "physics", "force" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var force ) ? force : 50, 1, 500 ),
				Blast = explodes ? pellets > 1 || what is WeaponKind.Shotgun ? 1.6f : 7 : 0,
				Fuse = Number( "fusetime", 0 ) / 1000,
				Speed = what switch { WeaponKind.Launcher => group.Contains( "rocket" ) ? 45 : 32, _ => 21 },
				Group = group.Length > 0 ? group : what is WeaponKind.Knife ? "melee_knife_core" : what is WeaponKind.Club ? "melee_baseball_core" : null,
				Sound = model,
				Flash = Within( "muzzle", "fx" ).ToLowerInvariant(),
				Missile = what is WeaponKind.Launcher ? group.Contains( "rocket" ) ? "cj_rpg_rocket" : episode.Length > 0 ? model.Replace( "glauncher", "grenade" ) : null : null
			};
		}
	}

	static string Plain( string model ) => string.Join( ' ', model.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Where( x => x is not ("w" or "e1" or "e2") ).Select( x => char.ToUpperInvariant( x[0] ) + x[1..] ) );
}

/// <summary>
/// Red Dead Redemption's weapons. Its files only describe kinds of them, such as "base_revolver". What sets the guns of a
/// kind apart is in the game's program, so that comes from what the game shows about each in its menus, as players have
/// written down.
/// </summary>
internal static class RdrWeapons
{
	/// <summary>How the game's menus rate a gun, from very low to very high.</summary>
	enum Bar { VeryLow, Low, Moderate, High, VeryHigh }

	/// <param name="Name">What its model's name starts with, without the "01x" that says which look it has.</param>
	/// <param name="Base">Which of the game's files describes its kind.</param>
	/// <param name="Rate">Seconds between shots.</param>
	sealed record Known( string Name, string Title, WeaponKind Kind, string Base, int Clip, Bar Power, Bar Range, float Rate, string Group, string Parts, string Sound );

	static readonly Known[] All =
	[
		new( "revolver_cattleman", "Cattleman Revolver", WeaponKind.Pistol, "base_pistol", 6, Bar.Low, Bar.Low, 0.5f, "ptl_cat", "pistol_cat", null ),
		new( "revolver_doubleaction", "Double-action Revolver", WeaponKind.Pistol, "base_pistol", 6, Bar.Moderate, Bar.Moderate, 0.27f, "ptl_dbl", "pistol_dbl", null ),
		new( "revolver_schofield", "Schofield Revolver", WeaponKind.Pistol, "base_pistol", 6, Bar.Moderate, Bar.Moderate, 0.4f, "ptl_sho", "pistol_sho", null ),
		new( "revolver_lemat", "LeMat Revolver", WeaponKind.Pistol, "base_pistol", 9, Bar.Moderate, Bar.Moderate, 0.4f, "ptl_lem", "pistol_lem", null ),
		new( "revolver_topbreak", "Top-break Revolver", WeaponKind.Pistol, "base_pistol", 6, Bar.Moderate, Bar.Moderate, 0.4f, "ptl_tbrk", "pistol_tbrk", "revolver_schofield" ),
		new( "revolver_walker", "Walker Revolver", WeaponKind.Pistol, "base_pistol", 6, Bar.High, Bar.Moderate, 0.5f, "ptl_wlkr", "pistol_wlkr", "revolver_cattleman" ),
		new( "pistol_volcanic", "Volcanic Pistol", WeaponKind.Pistol, "base_pistol", 8, Bar.Moderate, Bar.Low, 0.5f, "ptl_vol", "pistol_vol", null ),
		new( "pistol_semiauto", "Semi-automatic Pistol", WeaponKind.Pistol, "base_pistol", 7, Bar.Moderate, Bar.Low, 0.25f, "ptl_sauto", "pistol_sauto", null ),
		new( "pistol_highpower", "High Power Pistol", WeaponKind.Pistol, "base_pistol", 8, Bar.Moderate, Bar.Moderate, 0.25f, "ptl_hip", "pistol_hip", null ),
		new( "pistol_mauser", "Mauser Pistol", WeaponKind.Pistol, "base_pistol", 15, Bar.Moderate, Bar.Low, 0.1f, "ptl_maus", "pistol_maus", null ),
		new( "repeater_carbine", "Repeater Carbine", WeaponKind.Rifle, "base_repeater", 7, Bar.Low, Bar.Moderate, 0.9f, "rfl_lvrside", "rifle_lvr", null ),
		new( "repeater_winchester", "Winchester Repeater", WeaponKind.Rifle, "base_repeater", 10, Bar.Moderate, Bar.Moderate, 0.7f, "rfl", "rifle_lvr", null ),
		new( "repeater_henry", "Henry Repeater", WeaponKind.Rifle, "base_repeater", 12, Bar.High, Bar.High, 0.6f, "rfl", "rifle_lvr", null ),
		new( "repeater_evans", "Evans Repeater", WeaponKind.Rifle, "base_repeater", 22, Bar.High, Bar.High, 0.5f, "rfl_lvrside", "rifle_lvr", null ),
		new( "rifle_springfield", "Springfield Rifle", WeaponKind.Rifle, "base_rifle", 4, Bar.High, Bar.High, 1.67f, "rfl_trp", "rifle_trp", null ),
		new( "rifle_boltaction", "Bolt Action Rifle", WeaponKind.Rifle, "base_rifle", 5, Bar.VeryHigh, Bar.VeryHigh, 1, "rfl_bltstrip", "rifle_bltstrip", null ),
		new( "rifle_buffalo", "Buffalo Rifle", WeaponKind.Rifle, "base_rifle", 1, Bar.VeryHigh, Bar.VeryHigh, 1.5f, "rfl_buf", "rifle_buf", null ),
		new( "rifle_explosive", "Explosive Rifle", WeaponKind.Rifle, "base_rifle", 1, Bar.VeryHigh, Bar.VeryHigh, 1.4f, "rfl_bltstrip", "rifle_antitank", "rifle_boltaction" ),
		new( "rifle_blunderbuss", "Blunderbuss", WeaponKind.Shotgun, "base_shotgun", 1, Bar.VeryHigh, Bar.Moderate, 4, "rfl_bld", "rifle_bld", "shotgun_doublebarrel" ),
		new( "rifle_rollingblock", "Rolling Block Rifle", WeaponKind.Sniper, "base_sniperrifle", 1, Bar.VeryHigh, Bar.VeryHigh, 1.37f, "rfl_blk", "rifle_blk", "sniperrifle_rollingblock" ),
		new( "rifle_carcano", "Carcano Rifle", WeaponKind.Sniper, "base_sniperrifle", 5, Bar.VeryHigh, Bar.VeryHigh, 1, "rfl_bltsnipe", "rifle_bltsnipe", "sniperrifle_carcano" ),
		new( "shotgun_sawed", "Sawed-off Shotgun", WeaponKind.Shotgun, "base_shotgun", 2, Bar.High, Bar.Low, 0.3f, "rfl_saw", "rifle_brk", "shotgun_sawedoffshotgun" ),
		new( "shotgun_doublebarrel", "Double-barreled Shotgun", WeaponKind.Shotgun, "base_shotgun", 2, Bar.High, Bar.Low, 0.3f, "rfl_brk", "rifle_brk", null ),
		new( "shotgun_pumpaction", "Pump-action Shotgun", WeaponKind.Shotgun, "base_shotgun", 6, Bar.VeryHigh, Bar.Low, 0.9f, "rfl_pmp", "rifle_pmp", null ),
		new( "shotgun_semiauto", "Semi-auto Shotgun", WeaponKind.Shotgun, "base_shotgun", 5, Bar.VeryHigh, Bar.Low, 0.35f, "rfl_sauto", "rifle_sauto", null ),
		new( "throw_dynamite", "Dynamite", WeaponKind.Grenade, "base_thrown_exploding", 1, Bar.VeryHigh, Bar.Moderate, 1, "dyn", null, null ),
		new( "throw_molotov", "Fire Bottle", WeaponKind.Fire, "base_thrown_exploding", 1, Bar.High, Bar.Low, 1, "dyn", null, null ),
		new( "melee_tomahawk", "Tomahawk", WeaponKind.Blade, "base_thrown", 1, Bar.High, Bar.Low, 1, "tmh_base", null, null ),
		new( "p_gen_knife02", "Throwing Knives", WeaponKind.Blade, "base_thrown", 1, Bar.Moderate, Bar.Low, 0.8f, "tkn_base", null, null ),
		new( "melee_knife", "Knife", WeaponKind.Knife, "base_melee", 1, Bar.Moderate, Bar.VeryLow, 0.5f, "knf_base", null, "melee_knife" ),
		new( "melee_torch", "Torch", WeaponKind.Club, "base_melee", 1, Bar.Low, Bar.VeryLow, 0.6f, "knf_base", null, "melee_shovel" )
	];

	/// <summary>The files that describe its kinds of weapons.</summary>
	public static IEnumerable<string> Files => All.Select( x => $"{x.Base}.weap" ).Distinct();
	/// <summary>Models it lends to a weapon that are only ordinary things otherwise.</summary>
	public static IEnumerable<string> Models => All.Where( x => x.Name.StartsWith( "p_", StringComparison.Ordinal ) || x.Name.StartsWith( "throw_", StringComparison.Ordinal ) ).Select( x => $"{x.Name}01x" );

	/// <summary>How much health an ordinary person has there. Everything here is out of a hundred.</summary>
	const float Health = 30;

	/// <param name="model">As "revolver_cattleman01x". The "02x" is the same gun in gold or with engravings.</param>
	/// <param name="read">Gives one of <see cref="Files"/>, or null.</param>
	/// <returns>Null for what isn't a weapon somebody carries.</returns>
	public static WeaponSpec For( string model, Func<string, string> read )
	{
		var known = Array.Find( All, x => model.StartsWith( x.Name, StringComparison.OrdinalIgnoreCase ) && (model.Length == x.Name.Length || char.IsAsciiDigit( model[x.Name.Length] ) || model[x.Name.Length] == 'x') );
		if ( known is null ) return null;
		var text = read( $"{known.Base}.weap" ) ?? "";
		float Number( string name, float otherwise )
		{
			var at = text.IndexOf( name, StringComparison.Ordinal );
			// Longer names can end in a shorter one
			while ( at > 0 && !char.IsWhiteSpace( text[at - 1] ) ) at = text.IndexOf( name, at + 1, StringComparison.Ordinal );
			if ( at < 0 ) return otherwise;
			at += name.Length;
			while ( at < text.Length && text[at] is ' ' or '\t' ) at++;
			var end = at;
			while ( end < text.Length && (char.IsAsciiDigit( text[end] ) || text[end] is '.' or '-') ) end++;
			return float.TryParse( text.AsSpan( at, end - at ), NumberStyles.Float, CultureInfo.InvariantCulture, out var found ) ? found : otherwise;
		}
		var power = known.Power switch { Bar.VeryLow => 0.6f, Bar.Low => 0.8f, Bar.Moderate => 1, Bar.High => 1.25f, _ => 1.5f };
		var shotgun = known.Kind == WeaponKind.Shotgun;
		var look = model[known.Name.Length..].TrimEnd( 'x' ).TrimStart( '0' );
		var hit = Number( "HitPoints", 20 ) * 100 / Health * power;
		return new( RageGame.Rdr1, model.ToLowerInvariant(), known.Name, look is "1" or "" ? known.Title : $"{known.Title} ({(look == "2" ? "special" : look)})", known.Kind )
		{
			Damage = known.Kind switch { WeaponKind.Knife => 60, WeaponKind.Club => 35, WeaponKind.Blade => known.Power == Bar.High ? 120 : 90, WeaponKind.Grenade or WeaponKind.Fire => 0, WeaponKind.Shotgun => hit * 1.6f / 8, _ => hit },
			Interval = known.Rate,
			Automatic = known.Name == "pistol_mauser",
			Clip = known.Clip,
			Most = known.Kind switch { WeaponKind.Pistol => 120, WeaponKind.Rifle => 100, WeaponKind.Sniper => 40, WeaponKind.Shotgun => 60, WeaponKind.Knife or WeaponKind.Club => 0, _ => 20 },
			Range = known.Range switch { Bar.VeryLow => 1.8f, Bar.Low => shotgun ? 25 : 60, Bar.Moderate => shotgun ? 35 : 90, Bar.High => 150, _ => 300 },
			Spread = shotgun ? Math.Clamp( Number( "ProjectileSpreadAngle", 10 ) / 2, 1, 10 ) : known.Kind switch { WeaponKind.Sniper => 0.03f, WeaponKind.Rifle => 0.35f, _ => 0.8f },
			Pellets = shotgun ? 8 : 1,
			Force = Math.Clamp( Number( "Impulse", 60 ) * (shotgun ? 0.25f : 1), 5, 110 ),
			Blast = known.Name == "throw_dynamite" ? 7 : known.Name == "rifle_explosive" ? 4 : 0,
			Fuse = known.Name == "throw_dynamite" ? 4.5f : 0,
			Speed = known.Kind == WeaponKind.Blade ? 30 : Math.Clamp( Number( "Speed", 27 ), 10, 60 ) * 0.75f,
			Quick = known.Clip > 10 ? 1.5f : 1.15f,
			LoadsItself = known.Clip == 1 && known.Kind is (WeaponKind.Rifle or WeaponKind.Sniper or WeaponKind.Shotgun),
			Group = known.Group,
			Parts = known.Parts,
			Sound = known.Sound ?? known.Name,
			Flash = shotgun ? "muzzle_shotgun" : known.Kind == WeaponKind.Pistol ? "muzzle_pistol" : "muzzle_rifle"
		};
	}
}
